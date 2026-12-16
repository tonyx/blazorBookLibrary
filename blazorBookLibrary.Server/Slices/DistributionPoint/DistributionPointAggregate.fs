namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type DistributionPointAggregate =
    | DistributionPointAggregate of DistributionPoint

    member this.Value = let (DistributionPointAggregate dp) = this in dp
    member this.Id = this.Value.DistributionPointId.Value
    static member StorageName = "_DistributionPoint"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<DistributionPoint>(data, jsonOptions)
            |> DistributionPointAggregate
            |> Ok
        with ex ->
            sprintf "Failed to deserialize distribution point: %s" ex.Message |> Error
