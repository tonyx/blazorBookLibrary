namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.CommandHandler
open Sharpino.EventBroker
open Sharpino.Storage
open BookLibrary.Domain
open FsToolkit.ErrorHandling
open BookLibrary.Shared.Services
open BookLibrary.Shared.Commons
open BookLibrary.Utils
open Microsoft.Extensions.DependencyInjection
open Microsoft.AspNetCore.Identity
open blazorBookLibrary.Data
open BookLibrary.Services.UserMapping
open Sharpino.Cache
open BookLibrary.Details.Details

type ReviewService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        reviewViewerAsync: AggregateViewerAsync2<ReviewAggregate>,
        authorViewerAsync: AggregateViewerAsync2<AuthorAggregate>,
        editorViewerAsync: AggregateViewerAsync2<EditorAggregate>,
        bookViewerAsync: AggregateViewerAsync2<BookAggregate>,
        reservationViewerAsync: AggregateViewerAsync2<ReservationAggregate>,
        loanViewerAsync: AggregateViewerAsync2<LoanAggregate>,
        userViewerAsync: AggregateViewerAsync2<User>,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        userTenantResolverService: IUserTenantResolverService,
        scopeFactory: IServiceScopeFactory
    ) =

    let checkIsGlobalAdminOrTenantManager (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    let checkIsGlobalAdminOrTenantManagerOrPublicTenant (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManagerOrPublicTenant tenant context
        }

    let checkIsGlobalAdminOrTenantManagerOrSelf (context: UserContext) (ct: CancellationToken) (userId: UserId) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManagerOrSelf tenant context userId
        }

    new
        (
            eventStore: IEventStore<string>,
            userTenantResolverService: IUserTenantResolverService,
            scopeFactory: IServiceScopeFactory
        ) =
        let messageSenders = MessageSenders.NoSender

        let commentViewerAsync =
            getAggregateStorageFreshStateViewerAsync<ReviewAggregate, ReviewEvent, string> eventStore

        let authorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<AuthorAggregate, AuthorEvent, string> eventStore

        let editorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<EditorAggregate, EditorEvent, string> eventStore

        let bookViewerAsync =
            getAggregateStorageFreshStateViewerAsync<BookAggregate, BookEvent, string> eventStore

        let reservationViewerAsync =
            getAggregateStorageFreshStateViewerAsync<ReservationAggregate, ReservationEvent, string> eventStore

        let loanViewerAsync =
            getAggregateStorageFreshStateViewerAsync<LoanAggregate, LoanEvent, string> eventStore

        let userViewerAsync =
            getAggregateStorageFreshStateViewerAsync<User, UserEvent, string> eventStore

        let tenantViewerAsync =
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore

        ReviewService(
            eventStore,
            messageSenders,
            commentViewerAsync,
            authorViewerAsync,
            editorViewerAsync,
            bookViewerAsync,
            reservationViewerAsync,
            loanViewerAsync,
            userViewerAsync,
            tenantViewerAsync,
            userTenantResolverService,
            scopeFactory
        )

    new
        (
            secretsReader: SecretsReader,
            userTenantResolverService: IUserTenantResolverService,
            scopeFactory: IServiceScopeFactory
        ) =
        let connectionString = secretsReader.GetBookLibraryConnectionString()
        let eventStore = PgStorage.PgEventStore connectionString
        ReviewService(eventStore, userTenantResolverService, scopeFactory)

    member this.GetReviewAsync
        (context: UserContext, commentId: ReviewId, ?ct: CancellationToken)
        : TaskResult<Review, string> =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! userId =
                match context with
                | UserContext.Authenticated (userId, _) -> Ok userId
                | UserContext.Anonymous -> Error "no anonymous user allowed"
            do! checkIsGlobalAdminOrTenantManagerOrSelf context ct userId
            let! comment = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            do! comment.TenantId = tenantId |> Result.ofBool "Review tenant id not matching"
            return comment
        }

    member this.GetAllReviewsAsync(context: UserContext, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! result =
                StateView.getAllAggregateStatesAsync<ReviewAggregate, ReviewEvent, string> eventStore (Some ct)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, r) -> r.Value))

            return result |> List.filter (fun review -> review.TenantId = tenantId)
        }

    member this.GetPendingReviewsAsync(context: UserContext, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! result =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review -> review.Value.ApprovalStatus = ApprovalStatus.Pending && review.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, r) -> r.Value))

            return result
        }

    member this.AddReviewAsync(context: UserContext, comment: Review, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! user = userViewerAsync (Some ct) comment.UserId.Value |> TaskResult.map snd
            let! book = bookViewerAsync (Some ct) comment.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                match context with
                | UserContext.Authenticated(u, roles) when u = comment.UserId || roles |> List.contains Role.Admin -> Ok ()
                | _ -> Error "Not authorized to submit review for this user"

            do!
                book.TenantId = tenantId
                |> Result.ofBool $"Book {book.BookId} tenant id {book.TenantId} not matching"

            do!
                comment.TenantId = tenantId
                |> Result.ofBool $"Comment tenant id {comment.TenantId} not matching"

            let! loans =
                taskResult {
                    let! loans =
                        StateView.getAllFilteredAggregateStatesAsync<LoanAggregate, LoanEvent, string>
                            (fun loan ->
                                match loan.Value.Patron with
                                | RegisteredUser u ->
                                    u = comment.UserId
                                    && loan.Value.BookId = comment.BookId
                                    && loan.Value.TenantId = tenantId
                                    && loan.Value.LoanStatus.IsReturned
                                | Guest _ -> false)
                            eventStore
                            (Some ct)
                        |> TaskResult.map (fun x -> x |> List.map (fun (_, l) -> l.Value))

                    return loans
                }

            if loans.IsEmpty then
                return! Error "User has not borrowed this book"

            else
                let! result = runInitAsync<ReviewAggregate, ReviewEvent, string> eventStore messageSenders (ReviewAggregate comment) (Some ct)

                let bookKey =
                    DetailsCacheKey.OfType typeof<RefreshableBookDetails> (book.BookId.Value)

                DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| comment.ReviewId.Value |] bookKey

                let reviewKey = DetailsCacheKey.OfType typeof<RefreshableReviewDetails> (comment.ReviewId.Value)
                DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| comment.ReviewId.Value |] reviewKey

                return result
        }

    member this.EditReviewAsync
        (context: UserContext, commentId: ReviewId, editedComment: string, ?ct: CancellationToken)
        =
        let ct = ct |> Option.defaultValue CancellationToken.None
        let now = DateTime.UtcNow // todo: review and clarify the policies of dates "now"/"utc now"

        taskResult {
            let! review = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                review.TenantId = tenantId
                |> Result.ofBool $"Review tenant id {review.TenantId} not matching"

            do!
                match context with
                | UserContext.Anonymous -> Error "User is not authenticated"
                | UserContext.Authenticated(userId, _) ->
                    userId = review.UserId |> Result.ofBool "You can only edit your own reviews"

            let! result =
                CommandHandler.runAggregateCommandMdAsync<ReviewAggregate, ReviewEvent, string>
                    commentId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    (CommentCommand.Edit(editedComment, now))
                    (Some ct)

            let bookKey =
                DetailsCacheKey.OfType typeof<RefreshableBookDetails> (review.BookId.Value)

            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| commentId.Value |] bookKey

            let reviewKey = DetailsCacheKey.OfType typeof<RefreshableReviewDetails> (commentId.Value)
            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| commentId.Value |] reviewKey

            return result
        }

    member this.ApproveAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        let now = DateTime.UtcNow // todo: review and clarify the policies of dates "now"/"utc now"

        taskResult {
            let! review = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                review.TenantId = tenantId
                |> Result.ofBool $"Review tenant id {review.TenantId} not matching"

            do! checkIsGlobalAdminOrTenantManager context ct

            let! result =
                CommandHandler.runAggregateCommandMdAsync<ReviewAggregate, ReviewEvent, string>
                    commentId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    (CommentCommand.Approve now)
                    (Some ct)

            let bookKey =
                DetailsCacheKey.OfType typeof<RefreshableBookDetails> (review.BookId.Value)

            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| commentId.Value |] bookKey

            return result
        }

    member this.RejectAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        let now = DateTime.UtcNow // todo: review and clarify the policies of dates "now"/"utc now"

        taskResult {
            let! review = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                review.TenantId = tenantId
                |> Result.ofBool $"Review tenant id {review.TenantId} not matching"

            do! checkIsGlobalAdminOrTenantManager context ct

            let! result =
                CommandHandler.runAggregateCommandMdAsync<ReviewAggregate, ReviewEvent, string>
                    commentId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    (CommentCommand.Reject now)
                    (Some ct)

            return result
        }

    member this.ShowAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        let now = DateTime.UtcNow // todo: review and clarify the policies of dates "now"/"utc now"

        taskResult {
            let! review = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                review.TenantId = tenantId
                |> Result.ofBool $"Review tenant id {review.TenantId} not matching context id {tenantId}"

            do!
                match context with
                | UserContext.Anonymous -> Error "User is not authenticated"
                | UserContext.Authenticated(userId, _) ->
                    userId = review.UserId |> Result.ofBool "You can only edit your own reviews"

            let! result =
                CommandHandler.runAggregateCommandMdAsync<ReviewAggregate, ReviewEvent, string>
                    commentId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    (CommentCommand.Show now)
                    (Some ct)

            return result
        }

    member this.HideAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        let now = DateTime.UtcNow // todo: review and clarify the policies of dates "now"/"utc now"

        taskResult {
            let! review = reviewViewerAsync (Some ct) commentId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                review.TenantId = tenantId
                |> Result.ofBool $"Review tenant id {review.TenantId} not matching context id {tenantId}"

            do!
                match context with
                | UserContext.Anonymous -> Error "User is not authenticated"
                | UserContext.Authenticated(userId, _) ->
                    userId = review.UserId |> Result.ofBool "You can only edit your own reviews"

            let! result =
                CommandHandler.runAggregateCommandMdAsync<ReviewAggregate, ReviewEvent, string>
                    commentId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    (CommentCommand.Hide now)
                    (Some ct)

            let reviewKey =
                DetailsCacheKey.OfType typeof<RefreshableReviewDetails> (commentId.Value)

            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation
                [| commentId.Value; review.UserId.Value; review.BookId.Value |]
                reviewKey

            let bookKey =
                DetailsCacheKey.OfType typeof<RefreshableBookDetails> (review.BookId.Value)

            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation
                [| review.BookId.Value; review.UserId.Value |]
                bookKey

            let userKey =
                DetailsCacheKey.OfType typeof<RefreshableUserDetails> (review.UserId.Value)

            DetailsCache.Instance.UpdateMultipleAggregateIdAssociation
                [| review.UserId.Value; review.BookId.Value |]
                userKey

            return result
        }

    member this.GetReviewsOfBookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! book = bookViewerAsync (Some ct) bookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                book.TenantId = tenantId
                |> Result.ofBool $"Book tenant id {book.TenantId} not matching context id {tenantId}"

            do! checkIsGlobalAdminOrTenantManagerOrPublicTenant context ct

            let! reviews =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review -> review.Value.BookId = bookId && review.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, r) -> r.Value))

            let! users =
                reviews
                |> List.traverseTaskResultM (fun review ->
                    userViewerAsync (Some ct) review.UserId.Value
                    |> TaskResult.map (fun x -> x |> snd))

            let result = List.zip (users |> List.map (fun user -> user.AppUserInfo)) reviews
            return result
        }

    member this.GetApprovedVisibleReviewsOfBookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! book = bookViewerAsync (Some ct) bookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            do!
                book.TenantId = tenantId
                |> Result.ofBool $"Book tenant id {book.TenantId} not matching context id {tenantId}"

            // the user context will ensure that if the user is there is because is entitled
            // however, we may revew all the permission policies, for now only the tenant check is here
            // do! checkIsGlobalAdminOrTenantManagerOrSelf 

            let! reviews =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review ->
                        review.Value.BookId = bookId
                        && review.Value.ApprovalStatus.IsApproved
                        && not review.Value.Hidden
                        && review.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun x -> x |> List.map (fun (_, r) -> r.Value))

            let! users =
                reviews
                |> List.traverseTaskResultM (fun review ->
                    userViewerAsync (Some ct) review.UserId.Value |> TaskResult.map snd)

            let result = List.zip (users |> List.map (fun user -> user.AppUserInfo)) reviews
            return result
        }

    member this.GetReviewsOfUserAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None

        taskResult {
            let! user = userViewerAsync (Some ct) userId.Value |> TaskResult.map snd
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            // todo. fix
            // do! checkIsGlobalAdminOrTenantManagerOrSelf context ct user.UserId

            let! reviewsWithId =
                StateView.getAllFilteredAggregateStatesAsync<ReviewAggregate, ReviewEvent, string>
                    (fun review -> review.Value.UserId = userId && review.Value.TenantId = tenantId)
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

    interface IReviewService with
        member this.GetReviewAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetReviewAsync(context, commentId, ct)

        member this.GetAllReviewsAsync(context: UserContext, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetAllReviewsAsync(context, ct)

        member this.GetPendingReviewsAsync(context: UserContext, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetPendingReviewsAsync(context, ct)

        member this.AddReviewAsync(context: UserContext, review: Review, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.AddReviewAsync(context, review, ct)

        member this.EditReviewAsync
            (context: UserContext, commentId: ReviewId, editedComment: string, ?ct: CancellationToken)
            =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.EditReviewAsync(context, commentId, editedComment, ct)

        member this.ApproveAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.ApproveAsync(context, commentId, ct)

        member this.RejectAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.RejectAsync(context, commentId, ct)

        member this.ShowAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.ShowAsync(context, commentId, ct)

        member this.HideAsync(context: UserContext, commentId: ReviewId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.HideAsync(context, commentId, ct)

        member this.GetReviewsOfBookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetReviewsOfBookAsync(context, bookId, ct)

        member this.GetReviewsOfUserAsync(context: UserContext, userId: UserId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetReviewsOfUserAsync(context, userId, ct)

        member this.GetApprovedVisibleReviewsOfBookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
            let ct = ct |> Option.defaultValue CancellationToken.None
            this.GetApprovedVisibleReviewsOfBookAsync(context, bookId, ct)
