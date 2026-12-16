namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type TenantAggregate =
    | TenantAggregate of Tenant

    member this.Value = let (TenantAggregate tenant) = this in tenant
    member this.Id = this.Value.TenantId.Value
    static member StorageName = "_Tenant"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Tenant>(data, jsonOptions)
            |> TenantAggregate
            |> Ok
        with ex ->
            Error $"Error in deserializing {data} - {ex.Message}"
