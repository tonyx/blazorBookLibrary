
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type EditorCommand =
    | UpdateName of Name * DateTime
    | Seal of DateTime
    | Unseal of DateTime
    interface AggregateCommand<EditorAggregate, EditorEvent> with
        member this.Execute (editorAggregate: EditorAggregate) =
            let editor = editorAggregate.Value
            match this with
            | UpdateName (name, dateTime) ->
                editor.UpdateName name dateTime
                |> Result.map (fun e -> (EditorAggregate e, [NameUpdated(name, dateTime)]))
            | Seal dateTime ->
                editor.Seal dateTime
                |> Result.map (fun e -> (EditorAggregate e, [EditorSealed(dateTime)]))
            | Unseal dateTime ->
                editor.Unseal dateTime
                |> Result.map (fun e -> (EditorAggregate e, [EditorUnsealed(dateTime)]))

        member this.Undoer = None
