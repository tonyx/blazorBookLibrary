namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type NotificationAggregate =
    | NotificationAggregate of Notification

    member this.Value = let (NotificationAggregate notification) = this in notification
    member this.Id = this.Value.NotificationId.Value
    static member StorageName = "_Notification"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Notification>(data, jsonOptions)
            |> NotificationAggregate
            |> Ok
        with ex ->
            sprintf "Failed to deserialize notification: %s" ex.Message |> Error
