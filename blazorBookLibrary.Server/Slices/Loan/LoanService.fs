namespace BookLibrary.Services

open System.Threading
open Microsoft.Extensions.Configuration
open System
open Sharpino
open Sharpino.Cache
open FSharpPlus.Operators
open Sharpino.CommandHandler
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
open blazorBookLibrary.Shared.Infrastructure.Services
open blazorBookLibrary.Shared.Resources
open Microsoft.Extensions.Localization
open System.Globalization
open BookLibrary.Utils

type LoanService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        bookViewerAsync: AggregateViewerAsync2<BookAggregate>,
        authorViewerAsync: AggregateViewerAsync2<AuthorAggregate>,
        editorViewerAsync: AggregateViewerAsync2<EditorAggregate>,
        reservationViewerAsync: AggregateViewerAsync2<ReservationAggregate>,
        loanViewerAsync: AggregateViewerAsync2<LoanAggregate>,
        userViewerAsync: AggregateViewerAsync2<User>,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        distributionPointViewerAsync: AggregateViewerAsync2<DistributionPointAggregate>,
        userTenantResolverService: IUserTenantResolverService,
        reservationService: IReservationService,
        usersService: IUserService,
        notificationDispatcher: INotificationDispatcher,
        maxLoanPerUser: int,
        fromEmail: string,
        fromName: string,
        localizer: IStringLocalizer<SharedResources>,
        mailBodyRetriever: IMailBodyRetriever
    ) =

    let checkIsGlobalAdminOrTenantManager (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    let checkIsGlobalAdminOrTenantManagerOrSelf (context: UserContext) (ct: CancellationToken) (userId: UserId) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManagerOrSelf tenant context userId
        }

    member this.AddLoanAsync(context: UserContext, loan: Loan, dateTime: System.DateTime, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! book = bookViewerAsync (Some ct) loan.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

            do!
                book.TenantId = tenantId
                |> Result.ofBool $"Book tenant id {book.TenantId} does not match user tenant id {tenantId}"

            do! checkIsGlobalAdminOrTenantManager context ct

            do!
                book.Availability.CanCirculate
                |> Result.ofBool "This book is not available for loan"

            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) tenantId.Value
            let tenant = tenantAgg.Value

            match loan.Patron with
            | Guest _ ->
                do!
                    (tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic)
                    |> Result.ofBool "Guest loans are only allowed for public libraries"
                do!
                    book.Availability.AllowsGuest
                    |> Result.ofBool "This book is not available for guest loans"
            | RegisteredUser _ -> ()

            let! optDpName =
                match book.DistributionPoint with
                | None -> taskResult { return (localizer.GetString("Unspecified").Value) }

                | Some dpId ->
                    taskResult {
                        let! (_, dp) = distributionPointViewerAsync (ct |> Some) dpId.Value
                        return dp.Value.Name.Value
                    }

            let setCurrentLoanCommand = BookCommand.SetCurrentLoan(loan.LoanId, dateTime)

            let! result =
                runInitAndAggregateCommandMdAsync<BookAggregate, BookEvent, LoanAggregate, string>
                    book.BookId.Value
                    eventStore
                    messageSenders
                    (LoanAggregate loan)
                    ""
                    setCurrentLoanCommand
                    (ct |> Some)

            match loan.Patron with
            | RegisteredUser patronUserId ->
                let! user = userViewerAsync (Some ct) patronUserId.Value |> TaskResult.map snd
                let! userDetails = usersService.GetUserDetailsAsync(context, user.UserId, ct)

                let! _ =
                    notificationDispatcher.DispatchNotificationAsync(
                        context,
                        patronUserId,
                        tenantId,
                        Some $"/loans/{loan.LoanId.Value}",
                        ct
                    )
                    |> Task.map (fun _ -> Ok ())

                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                ()
            | Guest _ ->
                ()

            let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> tenantId.Value
            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| loan.LoanId.Value |] key
            let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(loan.BookId.Value, Some ct)

            return result
        }

    member this.GetLoanAsync(context: UserContext, id: LoanId, ?ct: CancellationToken) : TaskResult<Loan, string> =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! loan = loanViewerAsync (Some ct) id.Value |> TaskResult.map (fun (_, l) -> l.Value)
            match loan.Patron with
            | RegisteredUser patronUserId ->
                do! checkIsGlobalAdminOrTenantManagerOrSelf context ct patronUserId
            | Guest _ ->
                do! checkIsGlobalAdminOrTenantManager context ct
            return loan
        }

    member this.GetRefreshableLoanDetailsAsync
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
                            let! loan = loanViewerAsync (ct |> Some) loanId.Value |> TaskResult.map (fun (_, l) -> l.Value)
                            let! book = bookViewerAsync (ct |> Some) loan.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
                            let! userDetail =
                                match loan.Patron with
                                | RegisteredUser patronUserId ->
                                    usersService.GetUserDetailsAsync(context, patronUserId, ct) |> TaskResult.map Some
                                | Guest _ ->
                                    taskResult { return None }

                            do!
                                book.TenantId = tenantId
                                |> Result.ofBool
                                    $"Book tenant id {book.TenantId} does not match user tenant id {tenantId}"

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

    member this.GetLoansAsync(context: UserContext, ?ct: CancellationToken) : TaskResult<List<Loan>, string> =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! result =
                StateView.getAllAggregateStatesAsync<LoanAggregate, LoanEvent, string> eventStore (ct |> Some)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, l) -> l.Value))

            return result |> List.filter (fun l -> l.TenantId = tenantId)
        }

    member this.GetLoansOfUserInATenantAsync
        (context: UserContext, tenantId: TenantId, userId: UserId, ?ct: CancellationToken)
        : TaskResult<List<Loan>, string> =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManagerOrSelf context ct userId

            let! result =
                StateView.getAllFilteredAggregateStatesAsync<LoanAggregate, LoanEvent, string>
                    (fun (loan: LoanAggregate) ->
                        match loan.Value.Patron with
                        | RegisteredUser u -> loan.Value.TenantId = tenantId && u = userId
                        | Guest _ -> false)
                    eventStore
                    (ct |> Some)
                |> TaskResult.map (fun x -> x |>> (fun (_, l) -> l.Value))

            return result
        }

    member this.GetUnarchivedLoansAsync(context: UserContext, ?ct: CancellationToken) : TaskResult<List<Loan>, string> =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let isUnarchivedForTenant (loan: LoanAggregate) =
                loan.Value.TenantId = tenantId && not loan.Value.LoanStatus.IsArchived

            let! result =
                StateView.getAllFilteredAggregateStatesAsync<LoanAggregate, LoanEvent, string>
                    isUnarchivedForTenant
                    eventStore
                    (ct |> Some)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, l) -> l.Value))

            return result
        }

    member this.ReleaseLoanAsync
        (context: UserContext, loanId: LoanId, dateTime: System.DateTime, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! loan = loanViewerAsync (Some ct) loanId.Value |> TaskResult.map (fun (_, l) -> l.Value)
            let! book = bookViewerAsync (Some ct) loan.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
            let! (_, tenantAgg) = tenantViewerAsync (Some ct) loan.TenantId.Value
            let tenant = tenantAgg.Value

            let! distributionPointName =
                match book.DistributionPoint with
                | Some distributionPointId ->
                    distributionPointViewerAsync (Some ct) distributionPointId.Value
                    |> TaskResult.map (fun (_, x) -> x.Value.Name)
                | None -> taskResult { return NonEmptyName(localizer.GetString("Unspecified").Value) }

            let releaseLoanCommand = BookCommand.ReleaseLoan(loanId, dateTime)
            let releaseBookCommand = LoanCommand.Return dateTime

            match loan.Patron with
            | RegisteredUser patronUserId ->
                let! user = userViewerAsync (Some ct) patronUserId.Value |> TaskResult.map snd
                let userReleaseLoanCommandr = UserCommand.ReleaseLoan(loanId)
                printf "XXXX 100 running release lona async\n"
                let! result =
                    runThreeAggregateCommandsMdAsync<BookAggregate, BookEvent, LoanAggregate, LoanEvent, User, UserEvent, string>
                        book.BookId.Value
                        loan.LoanId.Value
                        user.Id
                        eventStore
                        messageSenders
                        ""
                        releaseLoanCommand
                        releaseBookCommand
                        userReleaseLoanCommandr
                        (ct |> Some)

                printf "XXXX 200 after running release lona async\n"
                let! _ =
                    notificationDispatcher.DispatchNotificationAsync(
                        context,
                        patronUserId,
                        loan.TenantId,
                        Some $"/loans/{loan.LoanId.Value}/release",
                        ct
                    )
                    |> Task.map (fun _ -> Ok ())

                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(loan.BookId.Value, Some ct)
                let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> loan.TenantId.Value
                let _ = DetailsCache.Instance.RefreshAsync(key, ct |> Some)
                return result
            | Guest _ ->
                do! checkIsGlobalAdminOrTenantManager context ct
                printf "XXXX 100 running release guest loan async\n"
                let! result =
                    runTwoNAggregateCommandsMdAsync<BookAggregate, BookEvent, LoanAggregate, LoanEvent, string>
                        [ book.BookId.Value ]
                        [ loan.LoanId.Value ]
                        eventStore
                        messageSenders
                        ""
                        [ releaseLoanCommand ]
                        [ releaseBookCommand ]
                        (ct |> Some)
                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(loan.BookId.Value, Some ct)
                let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> loan.TenantId.Value
                let _ = DetailsCache.Instance.RefreshAsync(key, ct |> Some)
                return result
        }

    member this.GetHistoryLoansOfUserAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            do! checkIsGlobalAdminOrTenantManagerOrSelf context ct userId

            let! loans =
                StateView.getAllFilteredAggregateStatesAsync<LoanAggregate, LoanEvent, string>
                    (fun loan ->
                        match loan.Value.Patron with
                        | RegisteredUser u -> u = userId && loan.Value.TenantId = tenantId
                        | Guest _ -> false)
                    eventStore
                    (ct |> Some)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, l) -> l.Value))

            return loans
        }

    member this.TransformReservationIntoLoanAsync
        (
            context: UserContext,
            reservationId: ReservationId,
            providedReservationCode: ReservationCode,
            now: DateTime,
            ?ct: CancellationToken
        ) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! reservation = reservationViewerAsync (Some ct) reservationId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! reservationDetails = reservationService.GetReservationDetailsAsync(context, reservationId, ct)

            let book = reservationDetails.Book

            do! book.NoLoan |> Result.ofBool "Book is already loaned"

            let! matchReservationCode =
                reservation.ReservationCode = providedReservationCode
                |> Result.ofBool "Reservation code must match"

            let makeReservationLoaned = ReservationCommand.Loan now

            let! loan = reservationDetails.ToLoan now

            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) book.TenantId.Value
            let tenant = tenantAgg.Value
            match reservation.Patron with
            | Guest _ ->
                do!
                    (tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic)
                    |> Result.ofBool "Guest loans are only allowed for public libraries"
                do!
                    book.Availability.AllowsGuest
                    |> Result.ofBool "This book is not available for guest loans"
            | RegisteredUser _ -> ()

            let setBookLoaned =
                BookCommand.SetCurrentLoanFromReservation(reservationId, loan.LoanId, now)

            let makeLoanFromReservation =
                UserCommand.LoanFromReservation(loan.LoanId, reservationId)

            let! optDpName =
                match book.DistributionPoint with
                | None -> taskResult { return (localizer.GetString("Unspecified").Value) }

                | Some dpId ->
                    taskResult {
                        let! (_, dp) = distributionPointViewerAsync (ct |> Some) dpId.Value
                        return dp.Value.Name.Value
                    }

            let! result =
                match reservation.Patron with
                | RegisteredUser patronUserId ->
                    taskResult {
                        let makeLoanFromReservation =
                            UserCommand.LoanFromReservation(loan.LoanId, reservationId)
                        let! res =
                            runInitAndThreeAggregateCommandsMdAsync<
                                ReservationAggregate,
                                ReservationEvent,
                                BookAggregate,
                                BookEvent,
                                User,
                                UserEvent,
                                string,
                                LoanAggregate
                             >
                                reservation.ReservationId.Value
                                book.BookId.Value
                                patronUserId.Value
                                eventStore
                                messageSenders
                                (LoanAggregate loan)
                                ""
                                makeReservationLoaned
                                setBookLoaned
                                makeLoanFromReservation
                                (ct |> Some)

                        let! _ =
                            notificationDispatcher.DispatchNotificationAsync(
                                context,
                                patronUserId,
                                reservation.TenantId,
                                Some $"/loans/{loan.LoanId.Value}",
                                ct
                            )
                            |> Task.map (fun _ -> Ok ())
                        let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                        return res
                    }
                | Guest _ ->
                    runInitAndTwoAggregateCommandsMdAsync<
                        ReservationAggregate,
                        ReservationEvent,
                        BookAggregate,
                        BookEvent,
                        string,
                        LoanAggregate
                     >
                        reservation.ReservationId.Value
                        book.BookId.Value
                        eventStore
                        messageSenders
                        (LoanAggregate loan)
                        ""
                        makeReservationLoaned
                        setBookLoaned
                        (ct |> Some)

            let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> reservation.ReservationId.Value

            let updateDetails =
                DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| loan.LoanId.Value |] key

            let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
            return result
        }

    member this.TransformReservationIntoLoanByPinAsync
        (context: UserContext, reservationId: ReservationId, pin: string, now: DateTime, ?ct: CancellationToken)
        =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! reservation = reservationViewerAsync (Some ct) reservationId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! reservationDetails = reservationService.GetReservationDetailsAsync(context, reservationId, ct)

            let book = reservationDetails.Book

            do! book.NoLoan |> Result.ofBool "Book is already loaned"

            // Compute the SHA-256 hash of the input PIN to match the GeneratePickupPin implementation.
            let pinBytes = System.Text.Encoding.UTF8.GetBytes(pin)
            let hashBytes = System.Security.Cryptography.SHA256.HashData(pinBytes)
            let pinHash = System.Convert.ToHexString(hashBytes).ToLowerInvariant()

            // VerifyPickupPin command validates the PIN hash and expiration time.
            let verifyPickupPin = ReservationCommand.VerifyPickupPin(pinHash, now)

            let! loan = reservationDetails.ToLoan now

            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) book.TenantId.Value
            let tenant = tenantAgg.Value
            match reservation.Patron with
            | Guest _ ->
                do!
                    (tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic)
                    |> Result.ofBool "Guest loans are only allowed for public libraries"
                do!
                    book.Availability.AllowsGuest
                    |> Result.ofBool "This book is not available for guest loans"
            | RegisteredUser _ -> ()

            let setBookLoaned =
                BookCommand.SetCurrentLoanFromReservation(reservationId, loan.LoanId, now)

            let makeLoanFromReservation =
                UserCommand.LoanFromReservation(loan.LoanId, reservationId)

            let! optDpName =
                match book.DistributionPoint with
                | None -> taskResult { return (localizer.GetString("Unspecified").Value) }

                | Some dpId ->
                    taskResult {
                        let! (_, dp) = distributionPointViewerAsync (ct |> Some) dpId.Value
                        return dp.Value.Name.Value
                    }

            let! result =
                match reservation.Patron with
                | RegisteredUser patronUserId ->
                    taskResult {
                        let makeLoanFromReservation =
                            UserCommand.LoanFromReservation(loan.LoanId, reservationId)
                        let! res =
                            runInitAndThreeAggregateCommandsMdAsync<
                                ReservationAggregate,
                                ReservationEvent,
                                BookAggregate,
                                BookEvent,
                                User,
                                UserEvent,
                                string,
                                LoanAggregate
                             >
                                reservation.ReservationId.Value
                                book.BookId.Value
                                patronUserId.Value
                                eventStore
                                messageSenders
                                (LoanAggregate loan)
                                ""
                                verifyPickupPin
                                setBookLoaned
                                makeLoanFromReservation
                                (ct |> Some)

                        let! _ =
                            notificationDispatcher.DispatchNotificationAsync(
                                context,
                                patronUserId,
                                reservation.TenantId,
                                Some $"/loans/{loan.LoanId.Value}",
                                ct
                            )
                            |> Task.map (fun _ -> Ok ())
                        let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                        return res
                    }
                | Guest _ ->
                    runInitAndTwoAggregateCommandsMdAsync<
                        ReservationAggregate,
                        ReservationEvent,
                        BookAggregate,
                        BookEvent,
                        string,
                        LoanAggregate
                     >
                        reservation.ReservationId.Value
                        book.BookId.Value
                        eventStore
                        messageSenders
                        (LoanAggregate loan)
                        ""
                        verifyPickupPin
                        setBookLoaned
                        (ct |> Some)

            let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> reservation.ReservationId.Value

            let updateDetails =
                DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| loan.LoanId.Value |] key

            let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
            return result
        }

    member this.TransformReservationIntoLoanByManagerAsync
        (
            context: UserContext,
            reservationId: ReservationId,
            now: DateTime,
            ?ct: CancellationToken
        ) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let! reservation = reservationViewerAsync (Some ct) reservationId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            do! reservation.IsPending |> Result.ofBool "Reservation is not pending"
            let! reservationDetails = reservationService.GetReservationDetailsAsync(context, reservationId, ct)
            let book = reservationDetails.Book

            do! book.NoLoan |> Result.ofBool "Book is already loaned"

            let! (pendingReservations: Reservation list) =
                StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                    (fun r -> r.Value.BookId = reservation.BookId && r.Value.TenantId = reservation.TenantId && r.Value.IsPending)
                    eventStore
                    (Some ct)
                |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

            let firstInQueue =
                pendingReservations
                |> List.sortBy (fun r -> (r.TimeSlot.Start, r.ReservedAt))
                |> List.tryHead

            do!
                match firstInQueue with
                | Some first when first.ReservationId = reservationId -> Ok ()
                | _ -> Error "Reservation is not the first in the queue"

            let makeReservationLoaned = ReservationCommand.Loan now
            let! loan = reservationDetails.ToLoan now

            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) book.TenantId.Value
            let tenant = tenantAgg.Value
            match reservation.Patron with
            | Guest _ ->
                do!
                    (tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic)
                    |> Result.ofBool "Guest loans are only allowed for public libraries"
                do!
                    book.Availability.AllowsGuest
                    |> Result.ofBool "This book is not available for guest loans"
            | RegisteredUser _ -> ()

            let setBookLoaned =
                BookCommand.SetCurrentLoanFromReservation(reservationId, loan.LoanId, now)

            let! optDpName =
                match book.DistributionPoint with
                | None -> taskResult { return (localizer.GetString("Unspecified").Value) }

                | Some dpId ->
                    taskResult {
                        let! (_, dp) = distributionPointViewerAsync (ct |> Some) dpId.Value
                        return dp.Value.Name.Value
                    }

            let! result =
                match reservation.Patron with
                | RegisteredUser patronUserId ->
                    taskResult {
                        let makeLoanFromReservation =
                            UserCommand.LoanFromReservation(loan.LoanId, reservationId)
                        let! res =
                            runInitAndThreeAggregateCommandsMdAsync<
                                ReservationAggregate,
                                ReservationEvent,
                                BookAggregate,
                                BookEvent,
                                User,
                                UserEvent,
                                string,
                                LoanAggregate
                             >
                                reservation.ReservationId.Value
                                book.BookId.Value
                                patronUserId.Value
                                eventStore
                                messageSenders
                                (LoanAggregate loan)
                                ""
                                makeReservationLoaned
                                setBookLoaned
                                makeLoanFromReservation
                                (ct |> Some)

                        let! _ =
                            notificationDispatcher.DispatchNotificationAsync(
                                context,
                                patronUserId,
                                reservation.TenantId,
                                Some $"/loans/{loan.LoanId.Value}",
                                ct
                            )
                            |> Task.map (fun _ -> Ok ())
                        let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                        return res
                    }
                | Guest _ ->
                    runInitAndTwoAggregateCommandsMdAsync<
                        ReservationAggregate,
                        ReservationEvent,
                        BookAggregate,
                        BookEvent,
                        string,
                        LoanAggregate
                     >
                        reservation.ReservationId.Value
                        book.BookId.Value
                        eventStore
                        messageSenders
                        (LoanAggregate loan)
                        ""
                        makeReservationLoaned
                        setBookLoaned
                        (ct |> Some)

            let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> reservation.ReservationId.Value

            let updateDetails =
                DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| loan.LoanId.Value |] key

            let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
            return result
        }

    member this.RemoveLoanAsync(context: UserContext, loanId: LoanId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! (_, loanAgg) = loanViewerAsync (ct |> Some) loanId.Value
            let loan = loanAgg.Value
            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) loan.TenantId.Value
            let tenant = tenantAgg.Value

            do!
                match context with
                | UserContext.Authenticated(_, roles) when roles |> List.contains (Role.Admin) -> Ok()
                | _ -> Error "User is not authorized to remove loan"

            let predicate = fun (loan: LoanAggregate) -> not loan.Value.InProgress

            let! result =
                runDeleteAsync<LoanAggregate, LoanEvent, string> eventStore messageSenders loanId.Value predicate (ct |> Some)

            return result
        }

    member this.ArchiveLoanAsync(context: UserContext, loanId: LoanId, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! (_, loanAgg) = loanViewerAsync (ct |> Some) loanId.Value
            let loan = loanAgg.Value
            let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) loan.TenantId.Value
            let tenant = tenantAgg.Value

            do!
                match context with
                | UserContext.Authenticated(_, roles) when roles |> List.contains (Role.Admin) -> Ok()
                | UserContext.Authenticated(userId, _) when userId = tenant.OwnerId -> Ok()
                | _ -> Error "User is not authorized to archive loan"

            let archiveCommand = LoanCommand.Archive(System.DateTime.UtcNow)

            let! result =
                runAggregateCommandMdAsync<LoanAggregate, LoanEvent, string>
                    loan.LoanId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    archiveCommand
                    (ct |> Some)

            let key =
                DetailsCacheKey.OfType typeof<RefreshableTenantDetails> loan.TenantId.Value

            let refresh = DetailsCache.Instance.RefreshAsync(key, ct |> Some)

            return result
        }

    new
        (
            eventStore: IEventStore<string>,
            reservationService: IReservationService,
            usersService: IUserService,
            notificationDispatcher: INotificationDispatcher,
            localizer: IStringLocalizer<SharedResources>,
            configuration: IConfiguration,
            mailBodyRetriever: IMailBodyRetriever,
            userTenantResolverService: IUserTenantResolverService
        ) =
        LoanService(
            eventStore,
            MessageSenders.NoSender,
            getAggregateStorageFreshStateViewerAsync<BookAggregate, BookEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<AuthorAggregate, AuthorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<EditorAggregate, EditorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<ReservationAggregate, ReservationEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<LoanAggregate, LoanEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<User, UserEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<DistributionPointAggregate, DistributionPointEvent, string> eventStore,
            userTenantResolverService,
            reservationService,
            usersService,
            notificationDispatcher,
            configuration.GetValue<int>("BooksLibrary:MaxLoanPerUser", 3),
            configuration.GetValue<string>("BooksLibrary:FromEmail", "noreply@blazorbooklibrary.com"),
            configuration.GetValue<string>("BooksLibrary:FromName", "Blazor Book Library"),
            localizer,
            mailBodyRetriever
        )

    new
        (
            configuration: IConfiguration,
            reservationService: IReservationService,
            usersService: IUserService,
            notificationDispatcher: INotificationDispatcher,
            localizer: IStringLocalizer<SharedResources>,
            mailBodyRetriever: IMailBodyRetriever,
            secretsReader: SecretsReader,
            userTenantResolverService: IUserTenantResolverService
        ) =
        LoanService(
            PgStorage.PgEventStore(secretsReader.GetBookLibraryConnectionString()),
            reservationService,
            usersService,
            notificationDispatcher,
            localizer,
            configuration,
            mailBodyRetriever,
            userTenantResolverService
        )

    new
        (
            connectionString: string,
            reservationService: IReservationService,
            usersService: IUserService,
            notificationDispatcher: INotificationDispatcher,
            localizer: IStringLocalizer<SharedResources>,
            configuration: IConfiguration,
            mailBodyRetriever: IMailBodyRetriever,
            userTenantResolverService: IUserTenantResolverService
        ) =
        LoanService(
            PgStorage.PgEventStore connectionString,
            reservationService,
            usersService,
            notificationDispatcher,
            localizer,
            configuration,
            mailBodyRetriever,
            userTenantResolverService
        )

    interface ILoanService with
        member this.AddLoanAsync(context: UserContext, loan: Loan, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.AddLoanAsync(context, loan, System.DateTime.Now, ct)

        member this.GetLoanAsync(context: UserContext, id: LoanId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetLoanAsync(context, id, ct)

        member this.GetUnarchivedLoansAsync(context: UserContext, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetUnarchivedLoansAsync(context, ct)

        member this.ReleaseLoanAsync(context: UserContext, loanId: LoanId, now: DateTime, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.ReleaseLoanAsync(context, loanId, now, ct)

        member this.GetLoansAsync(context: UserContext, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetLoansAsync(context, ct)

        member this.GetLoansOfUserInATenantAsync
            (context: UserContext, tenantId: TenantId, userId: UserId, ?ct: CancellationToken)
            =
            let ct = defaultArg ct CancellationToken.None
            this.GetLoansOfUserInATenantAsync(context, tenantId, userId, ct)

        member this.GetHistoryLoansOfUserAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetHistoryLoansOfUserAsync(context, userId, ct)

        member this.TransformReservationIntoLoanAsync
            (
                context: UserContext,
                reservationId: ReservationId,
                providedReservationCode: ReservationCode,
                now: DateTime,
                ?ct: CancellationToken
            ) =
            let ct = defaultArg ct CancellationToken.None
            this.TransformReservationIntoLoanAsync(context, reservationId, providedReservationCode, now, ct)

        member this.TransformReservationIntoLoanByPinAsync
            (context: UserContext, reservationId: ReservationId, pin: string, now: DateTime, ?ct: CancellationToken)
            =
            let ct = defaultArg ct CancellationToken.None
            this.TransformReservationIntoLoanByPinAsync(context, reservationId, pin, now, ct)

        member this.TransformReservationIntoLoanByManagerAsync
            (context: UserContext, reservationId: ReservationId, now: DateTime, ?ct: CancellationToken)
            =
            let ct = defaultArg ct CancellationToken.None
            this.TransformReservationIntoLoanByManagerAsync(context, reservationId, now, ct)

        member this.RemoveLoanAsync(context: UserContext, loanId: LoanId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveLoanAsync(context, loanId, ct)

        member this.ArchiveLoanAsync(context: UserContext, loanId: LoanId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.ArchiveLoanAsync(context, loanId, ct)
