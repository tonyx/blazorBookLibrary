namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.CommandHandler
open Sharpino.Cache
open FSharpPlus.Operators
open Sharpino.EventBroker
open Sharpino.Storage
open BookLibrary.Domain
open FsToolkit.ErrorHandling
open BookLibrary.Shared.Services
open BookLibrary.Shared.Commons
open BookLibrary.Utils
open System.Threading.Tasks
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.SignalR
open BookLibrary.Hubs

type NotificationService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        notificationViewerAsync: AggregateViewerAsync2<NotificationAggregate>,
        userTenantResolverService: IUserTenantResolverService,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        logger: ILogger<INotificationService>,
        hubContext: IHubContext<LibraryHub>
    ) =

    new (secretsReader: SecretsReader, logger: ILogger<INotificationService>, userTenantResolverService: IUserTenantResolverService, hubContext: IHubContext<LibraryHub>) =
        let connectionString = secretsReader.GetBookLibraryConnectionString()
        let messageSenders = MessageSenders.NoSender
        let eventStore = PgStorage.PgEventStore connectionString
        let tenantViewerAsync = getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore
        let notificationViewerAsync = getAggregateStorageFreshStateViewerAsync<NotificationAggregate, BookLibrary.Domain.NotificationEvent, string> eventStore
        NotificationService(eventStore, messageSenders, notificationViewerAsync, userTenantResolverService, tenantViewerAsync, logger, hubContext)

    member this.GetUnreadNotificationsForUser (context: UserContext, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        taskResult {
            let! userId = 
                match context with
                | UserContext.Authenticated (uId, _) -> Ok uId
                | _ -> Error "Access denied: unauthenticated"
            let filter = fun (n: NotificationAggregate) -> n.Value.UserId = userId && not n.Value.IsRead
            let! states = 
                StateView.getAllFilteredAggregateStatesAsync<NotificationAggregate, NotificationEvent, string>
                    filter
                    eventStore
                    (ct |> Some)
            let resultList = states |>> (fun (_, n) -> n.Value) |> List.sortByDescending (fun n -> n.CreatedAt)
            return resultList
        }

    member this.GetAllNotificationsForUser (context: UserContext, ?ct: CancellationToken) =
        let ct = ct |> Option.defaultValue CancellationToken.None
        taskResult {
            let! userId = 
                match context with
                | UserContext.Authenticated (uId, _) -> Ok uId
                | _ -> Error "Access denied: unauthenticated"
            let filter = fun (n: NotificationAggregate) -> n.Value.UserId = userId
            let! states = 
                StateView.getAllFilteredAggregateStatesAsync<NotificationAggregate, NotificationEvent, string>
                    filter
                    eventStore
                    (ct |> Some)
            let resultList = states |>> (fun (_, n) -> n.Value) |> List.sortByDescending (fun n -> n.CreatedAt)
            return resultList
        }

    member this.MarkAsRead (context: UserContext, notificationId: NotificationId, ?ct: CancellationToken) =
        taskResult {

            let! (_, notificationAgg) = notificationViewerAsync ct notificationId.Value
            let notification = notificationAgg.Value
            let! userId =
                match context with
                | UserContext.Authenticated (uId, _) -> Ok uId
                | _ -> Error "Access denied: unauthenticated"

            if userId = notification.UserId || context.IsInRole Role.Admin then
                ()
            else
                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct |> Option.defaultValue CancellationToken.None)
                let! (_, tenantAgg) = tenantViewerAsync ct tenantId.Value
                let tenant = tenantAgg.Value
                if not (tenant.IsManager userId) then
                    return! Error "Access denied: cannot modify another user's notifications"

            let command = NotificationCommand.MarkAsRead
            let! _ = 
                runAggregateCommandMdAsync<NotificationAggregate, NotificationEvent, string>
                    notificationId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    command
                    ct
            do! 
                task {
                    try
                        do! hubContext.Clients.All.SendAsync("NotificationChanged", notification.UserId.Value.ToString())
                    with ex ->
                        logger.LogError(ex, "Failed to broadcast NotificationChanged via SignalR")
                    return Ok()
                }
            return ()
        }

    member this.CreateNotification (context: UserContext, notification: Notification, ?ct: CancellationToken) =
        taskResult {
            // Permit system/admin context or the user themselves to push notifications

            let! userId = 
                match context with
                | UserContext.Authenticated (uId, _) -> Ok uId
                | _ -> Error "Access denied: cannot create notification for unauthenticated user"
            if userId = notification.UserId || context.IsInRole Role.Admin then
                ()
            else
                let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct |> Option.defaultValue CancellationToken.None)
                let! (_, tenantAgg) = tenantViewerAsync ct tenantId.Value
                let tenant = tenantAgg.Value
                if not (tenant.IsManager userId) then
                    return! Error "Access denied: unauthorized to create this notification"

            let! _ = 
                runInitAsync<NotificationAggregate, NotificationEvent, string>
                    eventStore
                    messageSenders
                    (NotificationAggregate notification)
                    ct
            do! 
                task {
                    try
                        do! hubContext.Clients.All.SendAsync("NotificationChanged", notification.UserId.Value.ToString())
                    with ex ->
                        logger.LogError(ex, "Failed to broadcast NotificationChanged via SignalR")
                    return Ok()
                }
            return ()
        }

    interface INotificationService with
        member this.GetUnreadNotificationsForUserAsync (context, ?ct) =
            this.GetUnreadNotificationsForUser(context, ?ct = ct)
        member this.GetAllNotificationsForUserAsync (context, ?ct) =
            this.GetAllNotificationsForUser(context, ?ct = ct)
        member this.MarkAsReadAsync (context, notificationId, ?ct) =
            this.MarkAsRead(context, notificationId, ?ct = ct)
        member this.CreateNotificationAsync (context, notification, ?ct) =
            this.CreateNotification(context, notification, ?ct = ct)
