namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type EditorAggregate =
    | EditorAggregate of Editor

    member this.Value = let (EditorAggregate editor) = this in editor
    member this.Id = this.Value.EditorId.Value
    static member StorageName = "_Editor"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Editor>(data, jsonOptions)
            |> EditorAggregate
            |> Ok
        with ex ->
            sprintf "Failed to deserialize editor: %s" ex.Message |> Error
