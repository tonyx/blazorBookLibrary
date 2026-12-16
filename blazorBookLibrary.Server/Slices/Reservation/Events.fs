namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type ReservationEvent =
    | NoOp
    | Canceled of CancellationReason
    // following is deprecated
    | CanceledByUser of Cancellation * DateTime * UserId
    | CanceledByLibrarian of Cancellation * DateTime
    | ReservationSealed of DateTime
    | ReservationUnsealed of DateTime
    | ReservationLoaned of DateTime
    | PickupPinGenerated2 of string * DateTime
    | PickupPinVerified2 of DateTime

    interface Event<ReservationAggregate> with
        member this.Process(reservationAggregate: ReservationAggregate) =
            let reservation = reservationAggregate.Value
            match this with
            | NoOp -> Ok reservation
            | Canceled reason -> reservation.Cancel reason
            | CanceledByUser(cancellation, dateTime, userId) -> reservation.CancelByUser cancellation dateTime userId
            | CanceledByLibrarian(cancellation, dateTime) -> reservation.CancelByLibrarian cancellation dateTime
            | ReservationSealed dateTime -> reservation.Seal dateTime
            | ReservationUnsealed dateTime -> reservation.Unseal dateTime
            | ReservationLoaned dateTime -> reservation.Loan dateTime
            | PickupPinGenerated2(pinHash, expiresAt) -> reservation.GeneratePickupPin(pinHash, expiresAt)
            | PickupPinVerified2 dateTime -> reservation.VerifyPickupPinAndLoan dateTime
            |> Result.map ReservationAggregate

    static member Deserialize(x: string) : Result<ReservationEvent, string> =
        try
            JsonSerializer.Deserialize<ReservationEvent>(x, jsonOptions) |> Ok
        with ex ->
            Error ex.Message

    member this.Serialize = JsonSerializer.Serialize(this, jsonOptions)
