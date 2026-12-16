namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type ReservationCommand =
    // deprecated
    | CancelByUser of Cancellation * DateTime * UserId
    | Cancel of CancellationReason
    | CancelByLibrarian of Cancellation * DateTime
    | Seal of DateTime
    | Unseal of DateTime
    | Loan of DateTime
    | GeneratePickupPin of string * DateTime
    | VerifyPickupPin of string * DateTime
    interface AggregateCommand<ReservationAggregate, ReservationEvent> with
        member this.Execute (reservationAggregate: ReservationAggregate) =
            let reservation = reservationAggregate.Value
            match this with
            | CancelByUser (cancellation, dateTime, userId) ->
                reservation.CancelByUser cancellation dateTime userId
                |> Result.map (fun r -> (ReservationAggregate r, [CanceledByUser(cancellation, dateTime, userId)]))
            | Cancel reason -> 
                reservation.Cancel reason
                |> Result.map (fun r -> (ReservationAggregate r, [ReservationEvent.Canceled reason ]))
            | CancelByLibrarian (cancellation, dateTime) ->
                reservation.CancelByLibrarian cancellation dateTime
                |> Result.map (fun r -> (ReservationAggregate r, [CanceledByLibrarian(cancellation, dateTime)]))
            | Seal dateTime ->
                reservation.Seal dateTime
                |> Result.map (fun r -> (ReservationAggregate r, [ReservationSealed(dateTime)]))
            | Unseal dateTime ->
                reservation.Unseal dateTime
                |> Result.map (fun r -> (ReservationAggregate r, [ReservationUnsealed(dateTime)]))
            | Loan dateTime ->
                reservation.Loan dateTime
                |> Result.map (fun r -> (ReservationAggregate r, [ReservationLoaned(dateTime)]))
            | GeneratePickupPin (pinHash, expiresAt) ->
                reservation.GeneratePickupPin (pinHash, expiresAt)
                |> Result.map (fun r -> (ReservationAggregate r, [PickupPinGenerated2(pinHash, expiresAt)]))
            | VerifyPickupPin (pinHash, dateTime) ->
                match reservation.PickupPinHash, reservation.PickupPinExpiresAt with
                | Some storedHash, Some expiresAt ->
                    if storedHash = pinHash && expiresAt >= dateTime then
                        reservation.VerifyPickupPinAndLoan dateTime
                        |> Result.map (fun r -> (ReservationAggregate r, [PickupPinVerified2(dateTime)]))
                    else if expiresAt < dateTime then
                        Error "Pickup PIN has expired"
                    else
                        Error "Invalid Pickup PIN"
                | _ -> Error "No active Pickup PIN for this reservation"

        member this.Undoer = None
