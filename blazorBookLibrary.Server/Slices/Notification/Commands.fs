namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type NotificationCommand =
    | MarkAsRead
    interface AggregateCommand<NotificationAggregate, NotificationEvent> with
        member this.Execute (notificationAggregate: NotificationAggregate) =
            let notification = notificationAggregate.Value
            match this with
            | MarkAsRead ->
                notification.MarkAsRead ()
                |> Result.map (fun n -> (NotificationAggregate n, [NotificationEvent.ReadMarked]))
        member this.Undoer = None
