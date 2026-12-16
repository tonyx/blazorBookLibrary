
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type EditorEvent =
    | NoOp
    | NameUpdated of Name * DateTime
    | EditorSealed of DateTime
    | EditorUnsealed of DateTime
    interface Event<EditorAggregate> with
        member this.Process (editorAggregate: EditorAggregate) : Result<EditorAggregate, string> =
            let editor = editorAggregate.Value
            match this with
            | NoOp ->
                Ok editor
            | NameUpdated (name, dateTime) ->
                editor.UpdateName name dateTime
            | EditorSealed dateTime ->
                editor.Seal dateTime
            | EditorUnsealed dateTime ->
                editor.Unseal dateTime
            |> Result.map EditorAggregate

    static member Deserialize (x: string): Result<EditorEvent, string> =
        try
            JsonSerializer.Deserialize<EditorEvent> (x, jsonOptions) |> Ok
        with
            | ex -> Error ex.Message
    
    member this.Serialize =
        JsonSerializer.Serialize (this, jsonOptions)