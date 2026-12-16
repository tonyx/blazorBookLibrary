
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type DistributionPointCommand =
    | Rename of NonEmptyName
    | UpdateInfo of Info
    | AddReferenceUser of UserId
    | RemoveReferenceUser of UserId
    interface AggregateCommand<DistributionPointAggregate, DistributionPointEvent> with
        member this.Execute (distributionPointAggregate: DistributionPointAggregate) =
            let distributionPoint = distributionPointAggregate.Value
            match this with
            | Rename name ->
                distributionPoint.Rename name
                |> Result.map (fun a -> (DistributionPointAggregate a, [Renamed(name)]))
            | UpdateInfo info ->
                distributionPoint.UpdateInfo info
                |> Result.map (fun a -> (DistributionPointAggregate a, [InfoUpdated(info)]))
            | AddReferenceUser userId ->
                distributionPoint.AddReferenceUser userId
                |> Result.map (fun a -> (DistributionPointAggregate a, [ReferenceUserAdded(userId)]))
            | RemoveReferenceUser userId ->
                distributionPoint.RemoveReferenceUser userId
                |> Result.map (fun a -> (DistributionPointAggregate a, [ReferenceUserRemoved(userId)]))

        member this.Undoer = None
