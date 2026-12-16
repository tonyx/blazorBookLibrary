
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type LoanCommand =
    | Return of DateTime
    | Archive of DateTime
    interface AggregateCommand<LoanAggregate, LoanEvent> with
        member this.Execute (loanAggregate: LoanAggregate) =
            let loan = loanAggregate.Value
            match this with
            | Return dateTime ->
                loan.Return dateTime
                |> Result.map (fun l -> (LoanAggregate l, [LoanReturned dateTime]))
            | Archive dateTime ->
                loan.Archive dateTime
                |> Result.map (fun l -> (LoanAggregate l, [LoanArchived dateTime]))

        member this.Undoer = None
