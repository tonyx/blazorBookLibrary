namespace BookLibrary.Domain

open Sharpino
open System.Text.Json
open FsToolkit.ErrorHandling
open BookLibrary.Shared.Commons
open System

type AuthorAggregate =
    | AuthorAggregate of Author

    member this.Value = let (AuthorAggregate author) = this in author
    member this.Id = this.Value.AuthorId.Value
    static member StorageName = "_Author"
    static member Version = "_01"
    member this.Serialize =
        (this.Value, jsonOptions) |> JsonSerializer.Serialize
    static member Deserialize (data: string) =
        try
            JsonSerializer.Deserialize<Author>(data, jsonOptions)
            |> AuthorAggregate
            |> Ok
        with ex -> Error ex.Message
