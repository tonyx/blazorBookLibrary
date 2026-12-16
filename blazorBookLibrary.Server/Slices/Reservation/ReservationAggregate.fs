namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type ReservationAggregate =
    | ReservationAggregate of Reservation

    member this.Value = let (ReservationAggregate reservation) = this in reservation
    member this.Id = this.Value.ReservationId.Value
    static member StorageName = "_Reservation"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Reservation>(data, jsonOptions)
            |> ReservationAggregate
            |> Ok
        with ex ->
            Error $"Error in deserializing {data} - {ex.Message}"
