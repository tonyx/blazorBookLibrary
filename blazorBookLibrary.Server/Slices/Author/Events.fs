namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type AuthorEvent =
    | NoOp
    | Renamed of Name * DateTime
    | IsniUpdated of Isni * DateTime
    | BookAdded of BookId
    | BookRemoved of BookId
    | Sealed of DateTime
    | Unsealed of DateTime
    | ImageUrlUpdated of Uri * DateTime
    | ImageUrlRemoved of DateTime
    | BioUpdated of string * DateTime
    | WikipediaUriUpdated of Uri * DateTime
    | WikipediaUriRemoved of DateTime

    interface Event<AuthorAggregate> with
        member this.Process(authorAggregate: AuthorAggregate) : Result<AuthorAggregate, string> =
            let author = authorAggregate.Value
            match this with
            | NoOp -> Ok author
            | Renamed(name, dateTime) -> author.Rename name dateTime
            | IsniUpdated(isni, dateTime) -> author.UpdateIsni isni dateTime
            | BioUpdated(bio, dateTime) -> author.UpdateBio bio dateTime
            | WikipediaUriUpdated(wikipediaUri, dateTime) -> author.UpdateWikipediaUri wikipediaUri dateTime
            | WikipediaUriRemoved dateTime -> author.RemoveWikipediaUri dateTime
            | ImageUrlUpdated(imageUrl, dateTime) -> author.UpdateImageUrl imageUrl dateTime
            | ImageUrlRemoved dateTime -> author.RemoveImageUrl dateTime
            | Sealed dateTime -> author.Seal dateTime
            | Unsealed dateTime -> author.Unseal dateTime
            | BookAdded bookId -> author |> Ok
            | BookRemoved bookId -> author |> Ok
            |> Result.map AuthorAggregate


    static member Deserialize(x: string) : Result<AuthorEvent, string> =
        try
            JsonSerializer.Deserialize<AuthorEvent>(x, jsonOptions) |> Ok
        with ex ->
            Error ex.Message

    member this.Serialize = JsonSerializer.Serialize(this, jsonOptions)
