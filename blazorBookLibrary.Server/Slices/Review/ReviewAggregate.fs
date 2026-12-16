namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type ReviewAggregate =
    | ReviewAggregate of Review

    member this.Value = let (ReviewAggregate review) = this in review
    member this.Id = this.Value.ReviewId.Value
    static member StorageName = "_Review"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Review>(data, jsonOptions)
            |> ReviewAggregate
            |> Ok
        with ex ->
            sprintf "Failed to deserialize review: %s" ex.Message |> Error
