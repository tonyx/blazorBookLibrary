namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.Cache
open Sharpino.CommandHandler
open Sharpino.EventBroker
open Sharpino.Definitions
open Sharpino.Core
open Sharpino.Storage
open BookLibrary.Domain
open FsToolkit.ErrorHandling
open System.Threading.Tasks
open BookLibrary.Domain
open BookLibrary.Shared.Services
open BookLibrary.Shared.Commons
open BookLibrary.Shared.Details
open BookLibrary.Details.Details
open Microsoft.Extensions.Configuration
open BookLibrary.Details.Details
open System.Globalization
open blazorBookLibrary.Shared.Infrastructure.Services
open BookLibrary.Utils

type ReservationService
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
        usersService: IUserService,
        notificationDispatcher: INotificationDispatcher,
        maxReservations: int,
        fromEmail: string,
        fromName: string,
        mailBodyRetriever: IMailBodyRetriever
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
            userService: IUserService,
            notificationDispatcher: INotificationDispatcher,
            configuration: IConfiguration,
            mailBodyRetriever: IMailBodyRetriever,
            userTenantResolverService: IUserTenantResolverService
        ) =
        let messageSenders = MessageSenders.NoSender

        let bookViewerAsync =
            getAggregateStorageFreshStateViewerAsync<BookAggregate, BookEvent, string> eventStore

        let authorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<AuthorAggregate, AuthorEvent, string> eventStore

        let editorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<EditorAggregate, EditorEvent, string> eventStore

        let reservationViewerAsync =
            getAggregateStorageFreshStateViewerAsync<ReservationAggregate, ReservationEvent, string> eventStore

        let loanViewerAsync =
            getAggregateStorageFreshStateViewerAsync<LoanAggregate, LoanEvent, string> eventStore

        let userViewerAsync =
            getAggregateStorageFreshStateViewerAsync<User, UserEvent, string> eventStore

        let tenantViewerAsync =
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore

        let distributionPointViewerAsync =
            getAggregateStorageFreshStateViewerAsync<DistributionPointAggregate, DistributionPointEvent, string> eventStore

        let maxReservations =
            configuration.GetValue<int>("BooksLibrary:MaxReservationsPerUser", 3)

        let fromEmail =
            configuration.GetValue<string>("BooksLibrary:FromEmail", "noreply@blazorbooklibrary.com")

        let fromName =
            configuration.GetValue<string>("BooksLibrary:FromName", "Blazor Book Library")

        ReservationService(
            eventStore,
            messageSenders,
            bookViewerAsync,
            authorViewerAsync,
            editorViewerAsync,
            reservationViewerAsync,
            loanViewerAsync,
            userViewerAsync,
            tenantViewerAsync,
            distributionPointViewerAsync,
            userTenantResolverService,
            userService,
            notificationDispatcher,
            maxReservations,
            fromEmail,
            fromName,
            mailBodyRetriever
        )

    new
        (
            configuration: IConfiguration,
            userService: IUserService,
            notificationDispatcher: INotificationDispatcher,
            mailBodyRetriever: IMailBodyRetriever,
            secretsReader: SecretsReader,
            userTenantResolverService: IUserTenantResolverService
        ) =
        let connectionString = secretsReader.GetBookLibraryConnectionString()
        let eventStore = PgStorage.PgEventStore connectionString

        ReservationService(
            eventStore,
            userService,
            notificationDispatcher,
            configuration,
            mailBodyRetriever,
            userTenantResolverService
        )

    member private this.MakeReservationRefresher(context: UserContext, id: ReservationId) =
        fun (ct: Option<CancellationToken>) ->
            taskResult {
                let ct = ct |> Option.defaultValue CancellationToken.None
                let! reservation = reservationViewerAsync (ct |> Some) id.Value |> TaskResult.map (fun (_, r) -> r.Value)
                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                let! book = bookViewerAsync (ct |> Some) reservation.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

                do!
                    book.TenantId = tenantId
                    |> Result.ofBool $"Book tenant id {book.TenantId} does not match user tenant id {tenantId}"

                let! userDetails =
                    match reservation.Patron with
                    | RegisteredUser patronUserId ->
                        // todo: will be investigate further - relaxed admin/self privilege check for book details / reservation details resolution
                        usersService.GetUserDetailsAsync(context, patronUserId, ct)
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

    member this.CancelReservationAsync(context: UserContext, reservationId: ReservationId, reason: CancellationReason, ?ct: CancellationToken) =
        taskResult {
            let ct = ct |> Option.defaultValue CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! reservation = reservationViewerAsync (ct |> Some) reservationId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            do!
                reservation.TenantId = tenantId
                |> Result.ofBool $"Reservation tenant id {reservation.TenantId} does not match user tenant id {tenantId}"

            do! 
                if (reason.IsRequestedByUser) then
                    match reservation.Patron with
                    | RegisteredUser patronUserId ->
                        checkIsGlobalAdminOrTenantManagerOrSelf context ct patronUserId
                    | Guest _ ->
                        checkIsGlobalAdminOrTenantManager context ct
                else
                    checkIsGlobalAdminOrTenantManager context ct
                
            let cancelReservationCommand = ReservationCommand.Cancel reason

            return! 
                runAggregateCommandMdAsync<ReservationAggregate, ReservationEvent,string>
                    reservationId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    cancelReservationCommand
                    (ct |> Some)
        }

    member this.MakeReservationDetailsBuilder
        (id: ReservationId, refresher: Option<CancellationToken> -> TaskResult<ReservationDetails, string>)
        =
        taskResult {
            let! reservationDetails = refresher (Some CancellationToken.None)

            return
                { ReservationDetails = reservationDetails
                  Refresher = refresher }
                :> RefreshableAsync<RefreshableReservationDetails>,
                [ id.Value
                  reservationDetails.Book.BookId.Value ]
        }

    member this.AddReservationAsync
        (
            context: UserContext,
            reservation: Reservation,
            dateTime: System.DateTime,
            shortLang: ShortLang,
            ?ct: CancellationToken
        ) =

        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! book = bookViewerAsync (Some ct) reservation.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)

            do!
                reservation.TimeSlot.IsFutureOf(dateTime)
                |> Result.ofBool "Reservation time slot must be in the future"

            match reservation.Patron with
            | Guest guest ->
                do!
                    reservation.TenantId = book.TenantId
                    |> Result.ofBool $"Book tenant id {book.TenantId} does not match reservation tenant id {reservation.TenantId}"

                let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) book.TenantId.Value
                let tenant = tenantAgg.Value
                do!
                    (tenant.TenantId = TenantId.Default || tenant.TenantVisibility.IsPublic)
                    |> Result.ofBool "Guest reservations and loans are only allowed for public libraries"

                do!
                    book.Availability.AllowsGuest
                    |> Result.ofBool "This book is not available for guest reservations"

                do! tenant.CheckGuestProximity guest.Coordinates

                do! book.NoLoan |> Result.ofBool "Book is currently loaned"

                let! (alreadyExistingReservations: Reservation list) =
                    StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                        (fun r -> r.Value.BookId = book.BookId && r.Value.TenantId = book.TenantId && r.Value.IsPending)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))
                do!
                    alreadyExistingReservations.IsEmpty
                    |> Result.ofBool "Book already has active reservations"

                let! result =
                    runInitAsync<ReservationAggregate, ReservationEvent, string> eventStore messageSenders (ReservationAggregate reservation) (ct |> Some)

                let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> reservation.ReservationId.Value
                let _ =
                    DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| reservation.ReservationId.Value |] key

                let managersAndOwner =
                    tenant.Patrons
                    |> List.choose (fun (uId, role) -> if role = PatronRole.Manager then Some uId else None)
                    |> fun managers -> tenant.OwnerId :: managers
                    |> List.distinct

                for managerOrOwnerId in managersAndOwner do
                    let managerContext =
                        (UserContext.Authenticated(managerOrOwnerId, [ Role.Admin ])).WithNewTenant(book.TenantId)
                    let! _ =
                        notificationDispatcher.DispatchNotificationAsync(
                            managerContext,
                            managerOrOwnerId,
                            book.TenantId,
                            Some $"/reservations/{reservation.ReservationId.Value}/manager",
                            ct
                        )
                        |> Task.map (fun _ -> Ok ())
                    ()

                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
                return result

            | RegisteredUser patronUserId ->
                do!
                    book.Availability.CanCirculate
                    |> Result.ofBool "This book is not available for circulation"
                let! user = userViewerAsync (Some ct) patronUserId.Value |> TaskResult.map snd
                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                do! checkIsGlobalAdminOrTenantManagerOrSelf context ct patronUserId

                let! userReservations =
                    StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                        (fun r ->
                            match r.Value.Patron with
                            | RegisteredUser u -> u = patronUserId && r.Value.TenantId = tenantId && r.Value.IsPending
                            | Guest _ -> false)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

                let! userHasEnoughReservations =
                    userReservations.Length < maxReservations
                    |> Result.ofBool "Already reached maximum number of reservations"

                let! alreadyExistingReservations = this.GetReservationsOfABookAsync(context, book.BookId, ct)

                do!
                    tenantId = book.TenantId
                    |> Result.ofBool $"Book tenant id {book.TenantId} does not match user tenant id {tenantId}"

                let! (_, tenantAgg) = tenantViewerAsync (ct |> Some) tenantId.Value
                let tenant = tenantAgg.Value

                let! noOverlaps =
                    alreadyExistingReservations
                    |> List.forall (fun r -> not (r.TimeSlot.Overlaps(reservation.TimeSlot)))
                    |> Result.ofBool "Reservation overlaps with existing reservation"

                let! userDetails = usersService.GetUserDetailsAsync(context, user.UserId, ct)

                let! result =
                    runInitAsync<ReservationAggregate, ReservationEvent, string> eventStore messageSenders (ReservationAggregate reservation) (ct |> Some)

                let key = DetailsCacheKey.OfType typeof<RefreshableTenantDetails> reservation.ReservationId.Value
                let _ =
                    DetailsCache.Instance.UpdateMultipleAggregateIdAssociation [| reservation.ReservationId.Value |] key

                let! _ =
                    notificationDispatcher.DispatchNotificationAsync(
                        context,
                        patronUserId,
                        tenantId,
                        Some $"/reservations/{reservation.ReservationId.Value}",
                        ct
                    )
                    |> Task.map (fun _ -> Ok ())

                let managersAndOwner =
                    tenant.Patrons
                    |> List.choose (fun (uId, role) -> if role = PatronRole.Manager then Some uId else None)
                    |> fun managers -> tenant.OwnerId :: managers
                    |> List.distinct

                for managerOrOwnerId in managersAndOwner do
                    let managerContext =
                        (UserContext.Authenticated(managerOrOwnerId, [ Role.Admin ])).WithNewTenant(tenantId)
                    let! _ =
                        notificationDispatcher.DispatchNotificationAsync(
                            managerContext,
                            managerOrOwnerId,
                            tenantId,
                            Some $"/reservations/{reservation.ReservationId.Value}/manager",
                            ct
                        )
                        |> Task.map (fun _ -> Ok ())
                    ()

                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(patronUserId.Value, Some ct)
                return result
        }

    member this.AddReservationAsync
        (context: UserContext, reservation: Reservation, dateTime: DateTime, ?ct: CancellationToken)
        =
        this.AddReservationAsync(context, reservation, dateTime, ShortLang.New "en", ?ct = ct)

    member this.GetAllReservationsAsync(context: UserContext, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! reservations =
                StateView.getAllAggregateStatesAsync<ReservationAggregate, ReservationEvent, string> eventStore (Some ct)
                |> TaskResult.map (fun reservations -> reservations |> List.map (fun (_, r) -> r.Value))

            return reservations |> List.filter (fun r -> r.TenantId = tenantId)
        }

    member this.GetReservationAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! reservation = reservationViewerAsync (ct |> Some) id.Value |> TaskResult.map snd
            // todo: will be investigate further - relaxed requiring admin/self privilege
            // match reservation.Patron with
            // | RegisteredUser u ->
            //     do! checkIsGlobalAdminOrTenantManagerOrSelf context ct u
            // | Guest _ ->
            //     do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! result = reservationViewerAsync (Some ct) id.Value |> TaskResult.map (fun (_, r) -> r.Value)

            do!
                result.TenantId = tenantId
                |> Result.ofBool $"Reservation tenant id {result.TenantId} does not match user tenant id {tenantId}"

            return result
        }

    member this.GetRefreshableReservationDetailsAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                this.MakeReservationRefresher(context, id)
                |> fun refresher -> this.MakeReservationDetailsBuilder(id, refresher)

        let key = DetailsCacheKey.OfType typeof<RefreshableReservationDetails> id.Value

        StateView.getRefreshableDetailsTaskResultAsync<RefreshableReservationDetails>
            (fun ct -> detailsBuilder ct)
            key
            ct

    member this.RemoveReservationAsync
        (context: UserContext, reservationId: ReservationId, dateTime: System.DateTime, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! reservation = this.GetReservationAsync(context, reservationId, ct)
            match reservation.Patron with
            | RegisteredUser u ->
                do! checkIsGlobalAdminOrTenantManagerOrSelf context ct u
            | Guest _ ->
                do! checkIsGlobalAdminOrTenantManager context ct

            let! result =
                runDeleteAsync<ReservationAggregate, ReservationEvent, string>
                    eventStore
                    messageSenders
                    reservationId.Value
                    (fun _ -> true)
                    (Some ct)

            let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(reservation.BookId.Value, Some ct)
            match reservation.Patron with
            | RegisteredUser u ->
                let! _ = DetailsCache.Instance.RefreshDependentDetailsAsync(u.Value, Some ct)
                ()
            | Guest _ -> ()
            return result
        }

    member this.GetReservationsAsync(context: UserContext, ids: List<ReservationId>, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None

            let! result =
                ids
                |> List.traverseTaskResultM (fun id -> this.GetReservationAsync(context, id, ct))

            return result
        }

    member this.RemoveExpiredReservationsAsync(context: UserContext, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let now = DateTime.UtcNow

            let! expiredReservations =
                StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                    (fun reservation -> reservation.Value.IsExpired now && reservation.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)
                |> TaskResult.map (fun reservations -> reservations |> List.map (fun (_, r) -> r.Value))

            let! result =
                expiredReservations
                |> List.traverseTaskResultM (fun reservation ->
                    this.RemoveReservationAsync(context, reservation.ReservationId, now, ct))

            return ()
        }

    member this.GeneratePickupPinAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! reservation = this.GetReservationAsync(context, id, ct)

            let isPatron =
                match reservation.Patron with
                | RegisteredUser u ->
                    match context.UserId with
                    | Some uid -> uid = u
                    | None -> false
                | Guest _ -> false

            let! _ =
                if isPatron then
                    TaskResult.ok ()
                else
                    checkIsGlobalAdminOrTenantManager context ct

            let rnd =
                System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 999999)

            let pin = string rnd

            let pinBytes = System.Text.Encoding.UTF8.GetBytes(pin)
            let hashBytes = System.Security.Cryptography.SHA256.HashData(pinBytes)
            let pinHash = System.Convert.ToHexString(hashBytes).ToLowerInvariant()

            let expiresAt = DateTime.UtcNow.AddMinutes(15.0)

            let generatePinCommand = ReservationCommand.GeneratePickupPin(pinHash, expiresAt)

            let! _ =
                runAggregateCommandMdAsync<ReservationAggregate, ReservationEvent, string>
                    id.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    generatePinCommand
                    (Some ct)

            return (pin, expiresAt)
        }

    member this.GetReservationsOfABookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! reservations =
                StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                    (fun r -> r.Value.BookId = bookId && r.Value.TenantId = tenantId && r.Value.IsPending)
                    eventStore
                    (Some ct)
                |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

            return reservations
        }

    member this.GetMyPendingReservationsAsync(context: UserContext, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! userId =
                match context with
                | UserContext.Authenticated(userId, _) -> Ok userId
                | UserContext.Anonymous  -> Error "User is not authenticated"
                
            let! reservations =
                StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                    (fun r ->
                        match r.Value.Patron with
                        | RegisteredUser u -> u = userId && r.Value.TenantId = tenantId && r.Value.IsPending
                        | Guest _ -> false)
                    eventStore
                    (Some ct)
                |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

            let! reservationDetails =
                reservations
                |> List.traverseTaskResultM (fun reservation ->
                    (this :> IReservationService)
                        .GetReservationDetailsAsync(context, reservation.ReservationId, ct))

            return reservationDetails
        }

    member this.IsReservationFirstInQueueAsync(context: UserContext, reservationId: ReservationId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None
        taskResult {
            let! reservation = reservationViewerAsync (Some ct) reservationId.Value |> TaskResult.map (fun (_, r) -> r.Value)
            if not reservation.IsPending then
                return false
            else
                let! book = bookViewerAsync (Some ct) reservation.BookId.Value |> TaskResult.map (fun (_, b) -> b.Value)
                if not book.NoLoan then
                    return false
                else
                    let! pendingReservations =
                        StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                            (fun r -> r.Value.BookId = reservation.BookId && r.Value.TenantId = reservation.TenantId && r.Value.IsPending)
                            eventStore
                            (Some ct)
                        |> TaskResult.map (List.ofSeq >> List.map (fun (_, r) -> r.Value))

                    let firstInQueue =
                        pendingReservations
                        |> List.sortBy (fun r -> (r.TimeSlot.Start, r.ReservedAt))
                        |> List.tryHead

                    match firstInQueue with
                    | Some first -> return first.ReservationId = reservationId
                    | None -> return false
        }

    interface IReservationService with
        member this.AddReservationAsync
            (context: UserContext, reservation: Reservation, shortLang: ShortLang, ?ct: CancellationToken)
            =
            let ct = defaultArg ct CancellationToken.None
            this.AddReservationAsync(context, reservation, DateTime.UtcNow, shortLang, ct)

        member this.GetReservationAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetReservationAsync(context, id, ct)

        member this.GetReservationDetailsAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
            taskResult {
                let ct = defaultArg ct CancellationToken.None
                let! refreshableDetails = this.GetRefreshableReservationDetailsAsync(context, id, ct)
                return refreshableDetails.ReservationDetails
            }

        member this.CancelReservationAsync(context: UserContext, reservationId: ReservationId, reason: CancellationReason, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.CancelReservationAsync(context, reservationId, reason, ct)

        member this.RemoveReservationAsync(context: UserContext, reservationId: ReservationId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveReservationAsync(context, reservationId, DateTime.UtcNow, ct)

        member this.GetReservationsAsync(context: UserContext, ids: List<ReservationId>, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetReservationsAsync(context, ids, ct)

        member this.RemoveExpiredReservationsAsync(context: UserContext, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveExpiredReservationsAsync(context, ct)

        member this.GeneratePickupPinAsync(context: UserContext, id: ReservationId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GeneratePickupPinAsync(context, id, ct)

        member this.GetAllPendingReservationsDetailsAsync(context: UserContext, ?ct: CancellationToken) =
            taskResult {
                let ct = defaultArg ct CancellationToken.None
                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                do! checkIsGlobalAdminOrTenantManager context ct

                let! reservations =
                    StateView.getAllFilteredAggregateStatesAsync<ReservationAggregate, ReservationEvent, string>
                        (fun reservation -> reservation.Value.IsPending && reservation.Value.TenantId = tenantId)
                        eventStore
                        (Some ct)
                    |> TaskResult.map (fun reservations -> reservations |> List.map (fun (_, r) -> r.Value))

                let! reservationDetails =
                    reservations
                    |> List.traverseTaskResultM (fun reservation ->
                        (this :> IReservationService)
                            .GetReservationDetailsAsync(context, reservation.ReservationId, ct))

                return reservationDetails
            }
        member this.GetMyPendingReservationsAsync (context: UserContext, ct: CancellationToken option): Task<Result<List<ReservationDetails>,string>> = 
            let ct = defaultArg ct CancellationToken.None
            this.GetMyPendingReservationsAsync(context, ct)

        member this.GetReservationsOfABookAsync(context: UserContext, bookId: BookId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetReservationsOfABookAsync(context, bookId, ct)

        member this.IsReservationFirstInQueueAsync(context: UserContext, reservationId: ReservationId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.IsReservationFirstInQueueAsync(context, reservationId, ct)

