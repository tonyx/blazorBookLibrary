namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type NotificationEvent =
    | NoOp
    | ReadMarked
    interface Event<NotificationAggregate> with
        member this.Process (notificationAggregate: NotificationAggregate) : Result<NotificationAggregate, string> =
            let notification = notificationAggregate.Value
            match this with
            | NoOp ->
                Ok notification
            | ReadMarked ->
                notification.MarkAsRead ()
            |> Result.map NotificationAggregate

    static member Deserialize (x: string): Result<NotificationEvent, string> =
        try
            JsonSerializer.Deserialize<NotificationEvent> (x, jsonOptions) |> Ok
        with
            | ex -> Error ex.Message
    
    member this.Serialize =
        JsonSerializer.Serialize (this, jsonOptions)
