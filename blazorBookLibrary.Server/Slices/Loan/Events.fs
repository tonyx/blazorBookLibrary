
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type LoanEvent =
    | NoOp
    | LoanReturned of DateTime
    | LoanArchived of DateTime
    interface Event<LoanAggregate> with
        member this.Process (loanAggregate: LoanAggregate) : Result<LoanAggregate, string> =
            let loan = loanAggregate.Value
            match this with
            | NoOp ->
                Ok loan
            | LoanReturned dateTime ->
                loan.Return dateTime
            | LoanArchived dateTime ->
                loan.Archive dateTime
            |> Result.map LoanAggregate

    static member Deserialize (x: string): Result<LoanEvent, string> =
        try
            JsonSerializer.Deserialize<LoanEvent> (x, jsonOptions) |> Ok
        with
            | ex -> Error ex.Message
    
    member this.Serialize =
        JsonSerializer.Serialize (this, jsonOptions)