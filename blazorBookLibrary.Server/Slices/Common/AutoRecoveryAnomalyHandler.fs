namespace BookLibrary.Services

open System
open System.Threading.Tasks
open Microsoft.Extensions.Logging
open Sharpino
open Sharpino.Core
open Sharpino.Storage
open Sharpino.Sanitizer
open BookLibrary.Domain
open BookLibrary.MessagesScheduler

type AutoRecoveryAnomalyHandler
    (
        eventStore: IEventStore<string>,
        logger: ILogger<AutoRecoveryAnomalyHandler>
    ) =

    let logAnomalyWarning (ctx: AnomalyContext) (aggId: Guid) =
        logger.LogWarning(
            "Evolve anomaly detected on aggregate {Type} (id: {Id}, event: {EventId}): {Error}. Attempting automated NoOp patch recovery...",
            ctx.AggregateType.Name,
            aggId,
            ctx.EventId,
            ctx.ErrorMessage
        )

    let logRecoveryResult (ctx: AnomalyContext) (aggId: Guid) (recoveryResult: Result<StreamSanitizationReport, string>) =
        match recoveryResult with
        | Ok report when not report.IsClean ->
            logger.LogInformation(
                "Automated recovery succeeded for {Type} {Id}. Applied actions: {Actions}",
                ctx.AggregateType.Name,
                aggId,
                report.Actions
            )
        | Ok _ ->
            logger.LogInformation(
                "Stream for {Type} {Id} evaluated as clean during recovery check.",
                ctx.AggregateType.Name,
                aggId
            )
        | Error err ->
            logger.LogError(
                "Automated recovery failed for {Type} {Id}: {Error}",
                ctx.AggregateType.Name,
                aggId,
                err
            )

    let logContextAnomalyWarning (ctx: AnomalyContext) =
        logger.LogWarning(
            "Context anomaly detected for {Type} (event: {EventId}): {Error}. Context stream recovery without aggregate ID is not automatically executed.",
            ctx.AggregateType.Name,
            ctx.EventId,
            ctx.ErrorMessage
        )

    interface IEvolveAnomalyHandler with
        member this.OnEvolveAnomaly(ctx: AnomalyContext) =
            match ctx.AggregateId with
            | Some aggId ->
                logAnomalyWarning ctx aggId

                let recoveryResult =
                    match ctx.AggregateType with
                    | t when t = typeof<BookAggregate> ->
                        sanitizeAggregateStream<BookAggregate, BookEvent, string> eventStore aggId BookEvent.NoOp None
                    | t when t = typeof<AuthorAggregate> ->
                        sanitizeAggregateStream<AuthorAggregate, AuthorEvent, string> eventStore aggId AuthorEvent.NoOp None
                    | t when t = typeof<EditorAggregate> ->
                        sanitizeAggregateStream<EditorAggregate, EditorEvent, string> eventStore aggId EditorEvent.NoOp None
                    | t when t = typeof<DistributionPointAggregate> ->
                        sanitizeAggregateStream<DistributionPointAggregate, DistributionPointEvent, string> eventStore aggId DistributionPointEvent.NoOp None
                    | t when t = typeof<LoanAggregate> ->
                        sanitizeAggregateStream<LoanAggregate, LoanEvent, string> eventStore aggId LoanEvent.NoOp None
                    | t when t = typeof<ReservationAggregate> ->
                        sanitizeAggregateStream<ReservationAggregate, ReservationEvent, string> eventStore aggId ReservationEvent.NoOp None
                    | t when t = typeof<ReviewAggregate> ->
                        sanitizeAggregateStream<ReviewAggregate, ReviewEvent, string> eventStore aggId ReviewEvent.NoOp None
                    | t when t = typeof<User> ->
                        sanitizeAggregateStream<User, UserEvent, string> eventStore aggId UserEvent.NoOp None
                    | t when t = typeof<TenantAggregate> ->
                        sanitizeAggregateStream<TenantAggregate, TenantEvent, string> eventStore aggId TenantEvent.NoOp None
                    | t when t = typeof<MailQueue> ->
                        sanitizeAggregateStream<MailQueue, MailQueueEvent, string> eventStore aggId MailQueueEvent.NoOp None
                    | _ ->
                        Error $"Unrecognized or unsupported aggregate type for automated recovery: {ctx.AggregateType.FullName}"

                logRecoveryResult ctx aggId recoveryResult
            | None ->
                logContextAnomalyWarning ctx

        member this.OnEvolveAnomalyAsync(ctx: AnomalyContext): Task<unit> =
            task {
                match ctx.AggregateId with
                | Some aggId ->
                    logAnomalyWarning ctx aggId

                    let! recoveryResult =
                        match ctx.AggregateType with
                        | t when t = typeof<BookAggregate> ->
                            sanitizeAggregateStreamAsync<BookAggregate, BookEvent, string> eventStore aggId BookEvent.NoOp None
                        | t when t = typeof<AuthorAggregate> ->
                            sanitizeAggregateStreamAsync<AuthorAggregate, AuthorEvent, string> eventStore aggId AuthorEvent.NoOp None
                        | t when t = typeof<EditorAggregate> ->
                            sanitizeAggregateStreamAsync<EditorAggregate, EditorEvent, string> eventStore aggId EditorEvent.NoOp None
                        | t when t = typeof<DistributionPointAggregate> ->
                            sanitizeAggregateStreamAsync<DistributionPointAggregate, DistributionPointEvent, string> eventStore aggId DistributionPointEvent.NoOp None
                        | t when t = typeof<LoanAggregate> ->
                            sanitizeAggregateStreamAsync<LoanAggregate, LoanEvent, string> eventStore aggId LoanEvent.NoOp None
                        | t when t = typeof<ReservationAggregate> ->
                            sanitizeAggregateStreamAsync<ReservationAggregate, ReservationEvent, string> eventStore aggId ReservationEvent.NoOp None
                        | t when t = typeof<ReviewAggregate> ->
                            sanitizeAggregateStreamAsync<ReviewAggregate, ReviewEvent, string> eventStore aggId ReviewEvent.NoOp None
                        | t when t = typeof<User> ->
                            sanitizeAggregateStreamAsync<User, UserEvent, string> eventStore aggId UserEvent.NoOp None
                        | t when t = typeof<TenantAggregate> ->
                            sanitizeAggregateStreamAsync<TenantAggregate, TenantEvent, string> eventStore aggId TenantEvent.NoOp None
                        | t when t = typeof<MailQueue> ->
                            sanitizeAggregateStreamAsync<MailQueue, MailQueueEvent, string> eventStore aggId MailQueueEvent.NoOp None
                        | _ ->
                            Task.FromResult(Error $"Unrecognized or unsupported aggregate type for automated recovery: {ctx.AggregateType.FullName}")

                    logRecoveryResult ctx aggId recoveryResult
                | None ->
                    logContextAnomalyWarning ctx
            }

