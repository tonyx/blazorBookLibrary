namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.Cache
open FSharpPlus.Operators
open Sharpino.CommandHandler
open Sharpino.EventBroker
open Sharpino.Definitions
open Sharpino.Core
open Sharpino.EventBroker
open Sharpino.Storage
open BookLibrary.Domain
open BookLibrary.Details
open FsToolkit.ErrorHandling
open System.Threading.Tasks
open BookLibrary.Domain
open BookLibrary.Shared.Services
open BookLibrary.Shared.Commons
open BookLibrary.Shared.Details
open BookLibrary.Details.Details
open Microsoft.Extensions.Configuration
open Microsoft.AspNetCore.Identity
open blazorBookLibrary.Data
open BookLibrary.Services.UserMapping
open BookLibrary.Utils
open Microsoft.Extensions.DependencyInjection
open FsToolkit.ErrorHandling

type DetailsService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        bookViewerAsync: AggregateViewerAsync2<BookAggregate>,
        authorViewerAsync: AggregateViewerAsync2<AuthorAggregate>,
        editorViewerAsync: AggregateViewerAsync2<EditorAggregate>,
        reservationViewerAsync: AggregateViewerAsync2<ReservationAggregate>,
        loanViewerAsync: AggregateViewerAsync2<LoanAggregate>,
        userViewerAsync: AggregateViewerAsync2<User>,
        reviewsViewerAsync: AggregateViewerAsync2<ReviewAggregate>,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        distributionPointViewerAsync: AggregateViewerAsync2<DistributionPointAggregate>,
        userTenantResolverService: IUserTenantResolverService,
        loanService: ILoanService,
        reservationService: IReservationService,
        reviewService: IReviewService,
        scopeFactory: IServiceScopeFactory
    ) =

    let checkIsGlobalAdminOrTenantManager (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    let isTenantAccessible (context: UserContext) (targetTenantId: TenantId) (activeTenantId: TenantId) (ct: CancellationToken) =
        task {
            let! tenantRes = tenantViewerAsync (Some ct) targetTenantId.Value
            match tenantRes with
            | Ok (_, tenantAgg) ->
                let tenant = tenantAgg.Value
                if tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic then
                    return true
                elif not context.IsAuthenticated then
                    return false
                else
                    let userId = context.UserId.Value
                    return context.IsInRole Role.Admin
                           || tenant.OwnerId = userId
                           || (tenant.Patrons |> List.exists (fun (p, _) -> p = userId))
                           || (tenant.InvitedPatrons |> List.exists (fun (p, _) -> p = userId))
            | Error _ ->
                return targetTenantId = TenantId.Default
        }

    member this.GetReviewsOfUserAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! user = userViewerAsync (Some ct) userId.Value |> TaskResult.map snd

            // todo: check permissions roles
            // do! user.Tenants |> Seq.contains context.TenantId |> Result.ofBool $"User '{user.AppUserInfo.Email}' doesn't have access to this tenant '{context.TenantId}'"

            let! reviewsWithId =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review -> review.Value.UserId = userId)
                    eventStore
                    (Some ct)

            let reviews = reviewsWithId |> List.ofSeq |> List.map (fun (_, r) -> r.Value)

            let! booksInvolved =
                reviews
                |> List.traverseTaskResultM (fun review ->
                    bookViewerAsync (Some ct) review.BookId.Value
                    |> TaskResult.map (fun x -> (x |> snd).Value))

            let result = List.zip booksInvolved reviews
            return result
        }

    member private this.MakeUserDetailsRefresher(context: UserContext, id: UserId) =
        fun (ct: Option<CancellationToken>) ->
            taskResult {
                let ct = ct |> Option.defaultValue CancellationToken.None
                let! user = userViewerAsync (Some ct) id.Value |> TaskResult.map snd

                // todo: check permissions roles
                // do! user.Tenants |> Seq.contains context.TenantId |> Result.ofBool $"User '{user.AppUserInfo.Email}' doesn't have access to this tenant '{context.TenantId}'"

                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

                let! futurereservations =
                    StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                        (fun r ->
                            match r.Value.Patron with
                            | RegisteredUser u -> u = id && r.Value.TenantId = tenantId && r.Value.IsPending
                            | Guest _ -> false)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

                let! currentLoans =
                    StateView.getAllFilteredAggregateStatesAsync<LoanAggregate, LoanEvent, string>
                        (fun l ->
                            match l.Value.Patron with
                            | RegisteredUser u -> u = id && l.Value.TenantId = tenantId && l.Value.InProgress
                            | Guest _ -> false)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (List.ofSeq >> List.map (fun (_, l) -> l.Value))

                let! reservedBooks =
                    futurereservations
                    |> List.traverseTaskResultM (fun reservation ->
                        bookViewerAsync (Some ct) reservation.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value))

                let reservationsAndBooks = List.zip futurereservations reservedBooks

                let! loansedBooks =
                    currentLoans
                    |> List.traverseTaskResultM (fun loan ->
                        bookViewerAsync (Some ct) loan.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value))

                let loansAndBooks = List.zip currentLoans loansedBooks

                let! booksAndReviews = this.GetReviewsOfUserAsync(context, id, ct)

                let! currentTenant = tenantViewerAsync (Some ct) user.CurrentTenant.Value |> TaskResult.map (fun (_, t) -> t.Value)

                let! distributionPoints =
                    StateView.getAllFilteredAggregateStatesAsync<DistributionPointAggregate, DistributionPointEvent, string>
                        (fun (dp: DistributionPointAggregate) ->
                            dp.Value.ReferenceUsers |> List.exists (fun (userId: UserId) -> userId = id)
                            && dp.Value.TenantId = tenantId)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (List.ofSeq >> List.map (fun (_, dp) -> dp.Value))

                return
                    { User = user
                      AppUser = user.AppUserInfo
                      CurrentTenant = currentTenant
                      FutureReservations = reservationsAndBooks
                      CurrentLoans = loansAndBooks
                      BooksAndReviews = booksAndReviews
                      RefarenceOfDistributionPoints = distributionPoints }
            }

    member private this.GetRefreshableUserDetailsAsync
        (context: UserContext, userId: UserId, ?ct: CancellationToken)
        : TaskResult<RefreshableUserDetails, string> =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None
                let refresher = this.MakeUserDetailsRefresher(context, userId)

                taskResult {
                    let! userDetails = refresher (Some ct)

                    return
                        { UserDetails = userDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableUserDetails>,
                        userId.Value::
                        (userDetails.CurrentLoans |>> fun (x, _) -> x.LoanId.Value)
                        @ [userDetails.CurrentTenant.TenantId.Value]
                        @ (userDetails.FutureReservations |>> fst |>> _.ReservationId.Value)
                        @ (userDetails.FutureReservations |>> snd |>>  _.BookId.Value)
                        @ (userDetails.CurrentLoans |>> snd |>> _.BookId.Value) 
                        @ (userDetails.BooksAndReviews |>> snd |>> _.ReviewId.Value)
                        @ (userDetails.BooksAndReviews |>> fst |>> _.BookId.Value)
                        @ (userDetails.RefarenceOfDistributionPoints |>> _.DistributionPointId.Value)
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableUserDetails> userId.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableUserDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetUserDetailsAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableUserDetails = this.GetRefreshableUserDetailsAsync(context, userId, ct)
            return refreshableUserDetails.UserDetails
        }

    member private this.GetRefreshableLoanDetailsAsync
        (context: UserContext, loanId: LoanId, ?ct: CancellationToken)
        : TaskResult<RefreshableLoanDetails, string> =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None

                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = ct |> Option.defaultValue CancellationToken.None
                            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! loan = loanViewerAsync (Some ct) loanId.Value |> TaskResult.map (fun (_, l) -> l.Value)

                            do!
                                loan.TenantId = tenantId
                                |> Result.ofBool $"Loan '{loanId}' doesn't belong to this tenant '{tenantId}'"

                            let! book = bookViewerAsync (Some ct) loan.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
                            let! userDetail =
                                match loan.Patron with
                                | RegisteredUser patronUserId ->
                                    this.GetUserDetailsAsync(context, patronUserId, ct) |> TaskResult.map Some
                                | Guest _ ->
                                    taskResult { return None }

                            return
                                { Loan = loan
                                  Book = book
                                  UserDetails = userDetail }
                        }

                taskResult {
                    let! loanDetails = refresher (Some ct)

                    let keyDependencies =
                        match loanDetails.UserDetails with
                        | Some u -> [ loanId.Value; loanDetails.Book.BookId.Value; u.User.Id ]
                        | None -> [ loanId.Value; loanDetails.Book.BookId.Value ]

                    return
                        { LoanDetails = loanDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableLoanDetails>,
                        keyDependencies
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableLoanDetails> loanId.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableLoanDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetLoanDetailsAsync
        (context: UserContext, loanId: LoanId, ?ct: CancellationToken)
        : TaskResult<LoanDetails, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableLoanDetails = this.GetRefreshableLoanDetailsAsync(context, loanId, ct)
            return refreshableLoanDetails.LoanDetails
        }

    member this.GetAllLoanDetailsAsync
        (context: UserContext, ?ct: CancellationToken)
        : TaskResult<List<LoanDetails>, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! allLoans = loanService.GetLoansAsync(context, ct)

            return!
                allLoans
                |> List.traverseTaskResultM (fun loan -> this.GetLoanDetailsAsync(context, loan.LoanId, ct))
        }

    member this.MakeReservationRefresher(context: UserContext, id: ReservationId) =
        fun (ct: Option<CancellationToken>) ->
            taskResult {
                let ct = ct |> Option.defaultValue CancellationToken.None
                let! activeTenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                let! reservation = reservationViewerAsync (ct |> Some) id.Value |> TaskResult.map (fun (_, r) -> r.Value)

                let! isAccessible = isTenantAccessible context reservation.TenantId activeTenantId ct
                do!
                    isAccessible
                    |> Result.ofBool $"Access denied to reservation '{id}' belonging to tenant '{reservation.TenantId}'"

                let! book = bookViewerAsync (ct |> Some) reservation.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
                let resContext = context.WithNewTenant(reservation.TenantId)
                let! userDetails =
                    match reservation.Patron with
                    | RegisteredUser patronUserId ->
                        // todo: will be investigate further - relaxed admin/self privilege check for book details / reservation details resolution
                        this.GetUserDetailsAsync(resContext, patronUserId, ct)
                        |> Task.map (function
                            | Ok ud -> Some ud
                            | Error _ -> None)
                    | Guest _ ->
                        task { return None }

                return
                    { Reservation = reservation
                      Book = book
                      UserDetails = userDetails }
            }

    member private this.GetRefreshableReservationDetailsAsync
        (context: UserContext, id: ReservationId, ?ct: CancellationToken)
        =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None
                let refresher = this.MakeReservationRefresher(context, id)
                this.MakeReservationDetailsBuilder(id, refresher, ct)

        let key = DetailsCacheKey.OfType typeof<RefreshableReservationDetails> id.Value

        StateView.getRefreshableDetailsTaskResultAsync<RefreshableReservationDetails>
            (fun ct -> detailsBuilder ct)
            key
            ct

    member this.GetReservationDetailsAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableDetails = this.GetRefreshableReservationDetailsAsync(context, id, ct)
            return refreshableDetails.ReservationDetails
        }

    member private this.MakeReservationDetailsBuilder
        (
            id: ReservationId,
            refresher: Option<CancellationToken> -> TaskResult<ReservationDetails, string>,
            ct: CancellationToken
        ) =
        taskResult {
            let! reservationDetails = refresher (Some ct)

            return
                { ReservationDetails = reservationDetails
                  Refresher = refresher }
                :> RefreshableAsync<RefreshableReservationDetails>,
                [ id.Value
                  reservationDetails.Reservation.BookId.Value
                  reservationDetails.Book.BookId.Value ]
        }

    member private this.GetRefreshableAuthorDetailsAsync(context: UserContext, id: AuthorId, ?ct: CancellationToken) =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None

                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = ct |> Option.defaultValue CancellationToken.None
                            let! activeTenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! author = authorViewerAsync (Some ct) id.Value |> TaskResult.map (fun (_, a) -> a.Value)

                            let! isAccessible = isTenantAccessible context author.TenantId activeTenantId ct
                            do!
                                isAccessible
                                |> Result.ofBool $"Access denied to author '{id}' belonging to tenant '{author.TenantId}'"

                            let! booksWithId =
                                StateView.getAllFilteredAggregateStatesAsync<BookAggregate, BookEvent, string>
                                    (fun book -> book.Value.TenantId = author.TenantId && (book.Value.Authors |> List.contains id))
                                    eventStore
                                    (Some ct)

                            let books = booksWithId |> List.ofSeq |> List.map (fun (_, b) -> b.Value)
                            return { Author = author; Books = books }
                        }

                taskResult {
                    let! authorDetails = refresher (Some ct)

                    return
                        { AuthorDetails = authorDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableAuthorDetails>,
                        id.Value :: (authorDetails.Books |>> _.BookId.Value)
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableAuthorDetails> id.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableAuthorDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetAuthorDetailsAsync(context: UserContext, id: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableAuthorDetails = this.GetRefreshableAuthorDetailsAsync(context, id, ct)
            return refreshableAuthorDetails.AuthorDetails
        }

    member this.GetAuthorsDetailsAsync(context: UserContext, ids: List<AuthorId>, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! detailsList =
                ids
                |> List.traverseTaskResultM (fun id -> this.GetAuthorDetailsAsync(context, id, ct))

            return detailsList
        }

    member private this.GetRefreshableBookDetailsAsync
        (context: UserContext, bookId: BookId, ?ct: CancellationToken)
        : TaskResult<RefreshableBookDetails, string> =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None

                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = ct |> Option.defaultValue CancellationToken.None
                            let! activeTenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! book = bookViewerAsync (ct |> Some) bookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

                            let! isAccessible = isTenantAccessible context book.TenantId activeTenantId ct
                            do!
                                isAccessible
                                |> Result.ofBool $"Access denied to book '{bookId}' belonging to tenant '{book.TenantId}'"

                            let! (_, tenantAgg) = tenantViewerAsync (Some ct) book.TenantId.Value
                            let tenant = tenantAgg.Value
                            let tenantRef = Some { TenantReference.TenantId = tenant.TenantId; Name = tenant.Name }

                            let bookContext = context.WithNewTenant(book.TenantId)

                            let! currentLoan =
                                match book.CurrentLoan with
                                | Some loanId ->
                                    taskResult {
                                        let! loan = this.GetLoanDetailsAsync(bookContext, loanId, ct)
                                        return loan |> Some
                                    }
                                | None -> taskResult { return None }

                            let! authors =
                                book.Authors
                                |> List.traverseTaskResultM (fun authorId ->
                                    authorViewerAsync (Some ct) authorId.Value |> TaskResult.map (fun (_, a) -> a.Value))

                            let! reservations = reservationService.GetReservationsOfABookAsync(bookContext, bookId, ct)

                            let! futureReservations =
                                reservations
                                |> List.traverseTaskResultM (fun reservation ->
                                    reservationService.GetReservationDetailsAsync(
                                        bookContext,
                                        reservation.ReservationId,
                                        ct
                                    )
                                    )

                            let! approvedVisibleReviews = this.GetApprovedVisibleReviewsOfBookAsync(bookContext, bookId, ct)

                            let! distributionPoint =
                                match book.DistributionPoint with
                                | None -> taskResult { return None }
                                | Some distributionPointId ->
                                    taskResult {
                                        let! distributionPoint =
                                            distributionPointViewerAsync (ct |> Some) distributionPointId.Value
                                            |> TaskResult.map (fun (_, y) -> y.Value)

                                        return distributionPoint |> Some
                                    }

                            return
                                { Authors = authors
                                  Book = book
                                  Tenant = tenantRef
                                  CurrentLoan = currentLoan
                                  DistributionPoint = distributionPoint
                                  ReservationsDetails = futureReservations
                                  ApprovedVisibleReviews = approvedVisibleReviews }
                        }

                taskResult {
                    let! bookDetails = refresher (Some ct)

                    return
                        { BookDetails = bookDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableBookDetails>,
                        bookId.Value
                        :: (if bookDetails.CurrentLoan.IsSome then
                                [ bookDetails.CurrentLoan.Value.Loan.LoanId.Value ]
                            else
                                [])
                        @ (if bookDetails.DistributionPoint.IsSome then
                                [ bookDetails.DistributionPoint.Value.DistributionPointId.Value ]
                            else
                                [])
                        @ (if bookDetails.Tenant.IsSome then
                                [ bookDetails.Tenant.Value.TenantId.Value ]
                            else
                                [])
                        @ (bookDetails.ReservationsDetails |>>  _.Reservation.ReservationId.Value)
                        @ (bookDetails.Authors |>> _.AuthorId.Value)
                        @ (bookDetails.ApprovedVisibleReviews |>> _.Review.ReviewId.Value)
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableBookDetails> bookId.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableBookDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetBookDetailsAsync
        (context: UserContext, bookId: BookId, ?ct: CancellationToken)
        : TaskResult<BookDetails, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableBookDetails = this.GetRefreshableBookDetailsAsync(context, bookId, ct)
            return refreshableBookDetails.BookDetails
        }

    member this.GetAllPendingReservationDetailsAsync
        (context: UserContext, ?ct: CancellationToken)
        : TaskResult<List<ReservationDetails>, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! reservations =
                StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                    (fun reservation -> reservation.Value.IsPending && reservation.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun reservations -> reservations |> List.map (fun (_, r) -> r.Value))

            return!
                reservations
                |> List.traverseTaskResultM (fun reservation ->
                    this.GetReservationDetailsAsync(context, reservation.ReservationId, ct))
        }

    member this.GetRefreshableReviewDetailsAsync
        (context: UserContext, reviewId: ReviewId, ?ct: CancellationToken)
        : TaskResult<RefreshableReviewDetails, string> =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None

                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = ct |> Option.defaultValue CancellationToken.None
                            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! review = reviewsViewerAsync (Some ct) reviewId.Value |> TaskResult.map (fun (_, r) -> r.Value)

                            do!
                                review.TenantId = tenantId
                                |> Result.ofBool $"Review '{reviewId}' doesn't belong to this tenant '{tenantId}'"

                            let! user = userViewerAsync (Some ct) review.UserId.Value |> TaskResult.map snd
                            let! book = bookViewerAsync (Some ct) review.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

                            let! authors =
                                book.Authors
                                |> List.traverseTaskResultM (fun authorId ->
                                    authorViewerAsync (ct |> Some) authorId.Value |> TaskResult.map (fun (_, a) -> a.Value))

                            return
                                { Review = review
                                  AppUser = user.AppUserInfo
                                  Book = book
                                  Authors = authors }
                        }

                taskResult {
                    let! reviewDetails = refresher (Some ct)

                    return
                        { ReviewDetails = reviewDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableReviewDetails>,
                        [ reviewId.Value; reviewDetails.Book.BookId.Value ]
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableReviewDetails> reviewId.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableReviewDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetRefreshableTenantDetailsAsync
        (context: UserContext, id: TenantId, ?ct: CancellationToken)
        : TaskResult<RefreshableTenantDetails, string> =
        let ct = defaultArg ct CancellationToken.None

        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let ct = ct |> Option.defaultValue CancellationToken.None

                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = ct |> Option.defaultValue CancellationToken.None
                            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! tenant = tenantViewerAsync (Some ct) id.Value |> TaskResult.map (fun (_, t) -> t.Value)
                            let! owner = userViewerAsync (Some ct) tenant.OwnerId.Value |> TaskResult.map snd

                            let! patrons =
                                tenant.Patrons
                                |> List.traverseTaskResultM (fun (patron, role) ->
                                    userViewerAsync (ct |> Some) patron.Value
                                    |> TaskResult.map (fun x -> (x |> snd, role)))

                            let! loans = loanService.GetUnarchivedLoansAsync(context, ct)

                            let! loansDetails =
                                loans
                                |> List.traverseTaskResultM (fun loan ->
                                    this.GetLoanDetailsAsync(context, loan.LoanId, ct))

                            let! reservationsDetails =
                                reservationService.GetAllPendingReservationsDetailsAsync(context, ct)

                            let! invitedPatrons =
                                tenant.InvitedPatrons
                                |> List.traverseTaskResultM (fun (invitedPatron, _) ->
                                    userViewerAsync (ct |> Some) invitedPatron.Value |> TaskResult.map snd)

                            let tenantDetails =
                                { Tenant = tenant
                                  Owner = owner
                                  Patrons = patrons
                                  InvitedPatrons = invitedPatrons
                                  UnarchLoanDetails = loansDetails
                                  PendingReservations = reservationsDetails }

                            return tenantDetails
                        }

                taskResult {
                    let! tenantDetails = refresher (Some ct)

                    return
                        { TenantDetails = tenantDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableTenantDetails>,
                        [ id.Value; tenantDetails.Tenant.OwnerId.Value ]
                        @ (tenantDetails.Patrons |>> fst |>> _.Id) 
                        @ (tenantDetails.InvitedPatrons |>> _.Id)
                        @ (tenantDetails.UnarchLoanDetails |>> _.Loan.LoanId.Value)
                        @ (tenantDetails.PendingReservations |>> _.Reservation.ReservationId.Value)
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> id.Value

        StateView.getRefreshableDetailsTaskResultAsync<RefreshableTenantDetails>
            (fun ct -> detailsBuilder ct)
            key
            (ct |> Some)

    member this.GetTenantDetailsAsync(context, tenantId, ?ct) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableTenantDetails = this.GetRefreshableTenantDetailsAsync(context, tenantId, ct)
            return refreshableTenantDetails.TenantDetails
        }

    member this.GetReviewDetailsAsync
        (context: UserContext, reviewId: ReviewId, ?ct: CancellationToken)
        : TaskResult<ReviewDetails, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! refreshableReviewDetails = this.GetRefreshableReviewDetailsAsync(context, reviewId, ct)
            return refreshableReviewDetails.ReviewDetails
        }

    member this.GetAllReviewsDetailsAsync
        (context: UserContext, ?ct: CancellationToken)
        : TaskResult<List<ReviewDetails>, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! reviews =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review -> review.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun reviews -> reviews |> List.map (fun (_, r) -> r.Value))

            return!
                reviews
                |> List.traverseTaskResultM (fun review -> this.GetReviewDetailsAsync(context, review.ReviewId, ct))
        }

    member this.GetApprovedVisibleReviewsOfBookAsync
        (context: UserContext, bookId: BookId, ?ct: CancellationToken)
        : TaskResult<List<ReviewDetails>, string> =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! book = bookViewerAsync (Some ct) bookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

            do!
                book.TenantId = tenantId
                |> Result.ofBool $"Book '{bookId}' doesn't belong to this tenant '{tenantId}'"

            let! reviews =
                reviewService.GetApprovedVisibleReviewsOfBookAsync(context, bookId, ct)
                |> TaskResult.map (fun reviews -> reviews |> List.map snd)

            return!
                reviews
                |> List.traverseTaskResultM (fun review -> this.GetReviewDetailsAsync(context, review.ReviewId, ct))
        }

    new
        (
            eventStore: IEventStore<string>,
            userTenantResolverService: IUserTenantResolverService,
            loanService: ILoanService,
            reservationService: IReservationService,
            reviewService: IReviewService,
            scopeFactory: IServiceScopeFactory
        ) =
        DetailsService(
            eventStore,
            MessageSenders.NoSender,
            getAggregateStorageFreshStateViewerAsync<BookAggregate, BookEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<AuthorAggregate, AuthorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<EditorAggregate, EditorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<ReservationAggregate, ReservationEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<LoanAggregate, LoanEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<User, UserEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<ReviewAggregate, ReviewEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<DistributionPointAggregate, DistributionPointEvent, string> eventStore,
            userTenantResolverService,
            loanService,
            reservationService,
            reviewService,
            scopeFactory
        )

    new
        (
            configuration: IConfiguration,
            userTenantResolverService: IUserTenantResolverService,
            loanService: ILoanService,
            reservationService: IReservationService,
            reviewService: IReviewService,
            scopeFactory: IServiceScopeFactory,
            secretsReader: SecretsReader
        ) =
        DetailsService(
            PgStorage.PgEventStore(secretsReader.GetBookLibraryConnectionString()),
            userTenantResolverService,
            loanService,
            reservationService,
            reviewService,
            scopeFactory
        )

    interface IDetailsService with
        member this.GetUserDetailsAsync(context, userId, ?ct) =
            this.GetUserDetailsAsync(context, userId, defaultArg ct CancellationToken.None)

        member this.GetLoanDetailsAsync(context, loanId, ?ct) =
            this.GetLoanDetailsAsync(context, loanId, defaultArg ct CancellationToken.None)

        member this.GetAllLoansDetailsAsync(context, ?ct) =
            this.GetAllLoanDetailsAsync(context, defaultArg ct CancellationToken.None)

        member this.GetBookDetailsAsync(context, bookId, ?ct) =
            this.GetBookDetailsAsync(context, bookId, defaultArg ct CancellationToken.None)

        member this.GetReservationDetailsAsync(context, reservationId, ?ct) =
            this.GetReservationDetailsAsync(context, reservationId, defaultArg ct CancellationToken.None)

        member this.GetAuthorDetailsAsync(context, authorId, ?ct) =
            this.GetAuthorDetailsAsync(context, authorId, defaultArg ct CancellationToken.None)

        member this.GetAuthorsDetailsAsync(context, ids, ?ct) =
            this.GetAuthorsDetailsAsync(context, ids, defaultArg ct CancellationToken.None)

        member this.GetAllPendingReservationsDetailsAsync(context, ?ct) =
            this.GetAllPendingReservationDetailsAsync(context, defaultArg ct CancellationToken.None)

        member this.GetReviewDetailsAsync(context, reviewId, ?ct) =
            this.GetReviewDetailsAsync(context, reviewId, defaultArg ct CancellationToken.None)

        member this.GetAllReviewsDetailsAsync(context, ?ct) =
            this.GetAllReviewsDetailsAsync(context, defaultArg ct CancellationToken.None)

        member this.GetApprovedVisibleReviewsOfBookAsync(context, bookId, ?ct) =
            this.GetApprovedVisibleReviewsOfBookAsync(context, bookId, defaultArg ct CancellationToken.None)

        member this.GetTenantDetailsAsync(context, tenantId, ?ct) =
            this.GetTenantDetailsAsync(context, tenantId, defaultArg ct CancellationToken.None)
