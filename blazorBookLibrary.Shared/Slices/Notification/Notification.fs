namespace BookLibrary.Domain

open System
open BookLibrary.Shared.Commons

type NotificationId =
    | NotificationId of Guid
    with
        static member New () = NotificationId (Guid.NewGuid())
        member this.Value =
            match this with
            | NotificationId v -> v

type Notification =
    { NotificationId: NotificationId
      UserId: UserId
      Title: string
      Content: string
      IsRead: bool
      CreatedAt: DateTime
      ActionUrl: string option }
    with
        static member New (userId: UserId, title: string, content: string, ?actionUrl: string) =
            { NotificationId = NotificationId.New()
              UserId = userId
              Title = title
              Content = content
              IsRead = false
              CreatedAt = DateTime.UtcNow
              ActionUrl = actionUrl }

        member this.MarkAsRead () =
            { this with IsRead = true } |> Ok
