namespace BookLibrary.Domain

open System.Text.Json
open BookLibrary.Shared.Commons

type LoanAggregate =
    | LoanAggregate of Loan

    member this.Value = let (LoanAggregate loan) = this in loan
    member this.Id = this.Value.LoanId.Value
    static member StorageName = "_Loan"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Loan>(data, jsonOptions)
            |> LoanAggregate
            |> Ok
        with ex ->
            Error $"Error in deserializing {data} - {ex.Message}"
