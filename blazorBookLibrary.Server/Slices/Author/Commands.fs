namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type AuthorCommand =
    | Rename of Name * DateTime
    | UpdateIsni of Isni * DateTime
    | Seal of DateTime
    | Unseal of DateTime
    | UpdateImageUrl of Uri * DateTime
    | RemoveImageUrl of DateTime
    | UpdateBio of string * DateTime
    | UpdateWikipediaUri of Uri * DateTime
    | RemoveWikipediaUri of DateTime

    interface AggregateCommand<AuthorAggregate, AuthorEvent> with
        member this.Execute(authorAggregate: AuthorAggregate) =
            let author = authorAggregate.Value
            match this with
            | Rename(name, dateTime) ->
                author.Rename name dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ Renamed(name, dateTime) ]))
            | UpdateIsni(isni, dateTime) ->
                author.UpdateIsni isni dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ IsniUpdated(isni, dateTime) ]))
            | UpdateBio(bio, dateTime) ->
                author.UpdateBio bio dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ BioUpdated(bio, dateTime) ]))
            | UpdateWikipediaUri(wikipediaUri, dateTime) ->
                author.UpdateWikipediaUri wikipediaUri dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ WikipediaUriUpdated(wikipediaUri, dateTime) ]))
            | RemoveWikipediaUri dateTime ->
                author.RemoveWikipediaUri dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ WikipediaUriRemoved(dateTime) ]))
            | UpdateImageUrl(imageUrl, dateTime) ->
                author.UpdateImageUrl imageUrl dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ ImageUrlUpdated(imageUrl, dateTime) ]))
            | RemoveImageUrl dateTime ->
                author.RemoveImageUrl dateTime
                |> Result.map (fun a -> (AuthorAggregate a, [ ImageUrlRemoved(dateTime) ]))
            | Seal dateTime -> author.Seal dateTime |> Result.map (fun a -> (AuthorAggregate a, [ Sealed(dateTime) ]))
            | Unseal dateTime -> author.Unseal dateTime |> Result.map (fun a -> (AuthorAggregate a, [ Unsealed(dateTime) ]))

        member this.Undoer = None
