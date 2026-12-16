namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.Cache
open FSharpPlus.Operators
open Sharpino.CommandHandler
open Sharpino.EventBroker
open Sharpino.Definitions
open Sharpino.Core
open Sharpino.EventBroker
open Sharpino.Storage
open BookLibrary.Domain
open BookLibrary.Details
open FsToolkit.ErrorHandling
open System.Threading.Tasks
open BookLibrary.Domain
open BookLibrary.Shared.Services
open System.Runtime.InteropServices
open BookLibrary.Shared.Commons
open BookLibrary.Shared.Details
open BookLibrary.Details.Details
open Microsoft.Extensions.Configuration
open BookLibrary.Shared
open BookLibrary.Utils
open Sharpino.Sanitizer
open BookLibrary.MessagesScheduler

type AdminService
    (
        eventStore: IEventStore<string>,
        messageSender: MessageSenders,
        vectorDbService: IVectorDbService,
        bookService: IBookService,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        userTenantResolverService: IUserTenantResolverService
    ) =
    let checkIsGlobalAdminOrTenantManager (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (Some ct) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    let checkIsGlobalAdminOrTenantManagerForDistributionPoint (context: UserContext) (ct: CancellationToken) (dpId: DistributionPointId) =
        taskResult {
            let! (_, dp) =
                StateView.getAggregateFreshStateAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    dpId.Value
                    eventStore
                    (Some ct)
            match context with
            | UserContext.Authenticated(_, roles) when roles |> List.contains Role.Admin -> return ()
            | _ ->
                let! callerTenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                if dp.Value.TenantId <> callerTenantId then
                    return! Error "Distribution point does not belong to the user's tenant"
                else
                    let! tenant = tenantViewerAsync (Some ct) callerTenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
                    return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    new
        (
            secretsReader: SecretsReader,
            configuration: IConfiguration,
            vectorDbService: IVectorDbService,
            bookService: IBookService,
            userTenantResolverService: IUserTenantResolverService
        ) =
        AdminService(
            PgStorage.PgEventStore(secretsReader.GetBookLibraryConnectionString()),
            MessageSenders.NoSender,
            vectorDbService,
            bookService,
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> (
                PgStorage.PgEventStore(secretsReader.GetBookLibraryConnectionString())
            ),
            userTenantResolverService
        )

    member this.PurgeVectorsReferringDroppedBooksAsync(context: UserContext, ?ct) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! vectorDbItemsWithBookIds = vectorDbService.ReadAllEmbeddingIdsWithBookIdsAsync(tenantId, ?ct = Some ct)

            let! results =
                vectorDbItemsWithBookIds
                |> Seq.map (fun (embeddingDataId, bookId) ->
                    task {
                        let! bookResult = bookService.GetBookAsync(context, bookId, ?ct = Some ct)
                        return (embeddingDataId, bookResult.IsError)
                    })
                |> Task.WhenAll

            let unexistingBookReferedBookIds =
                results |> Array.filter snd |> Array.map fst |> Array.toList

            if not unexistingBookReferedBookIds.IsEmpty then
                let! _ = vectorDbService.RemoveEmbeddingsAsync(unexistingBookReferedBookIds, ?ct = Some ct)
                return ()
            else
                return ()
        }

    member this.AdjustBookStatesReferringMissingEmbeddingsAsync(context: UserContext, ?ct) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let embeddingIsSome = BookSearchCriteria(fun b -> b.OptionalEmbedding.IsSome)
            let! booksWithEmbeddings = bookService.GetAllAsync(context, criteria = embeddingIsSome, ?ct = Some ct)

            let bookIdsEmbeddingIds =
                booksWithEmbeddings |> List.map (fun b -> b.BookId.Value, b.OptionalEmbedding.Value)

            let embeddingIds = bookIdsEmbeddingIds |>> snd
            let! missingEmbeddingIds = vectorDbService.EnquiryForMissingEmbeddingsAsync(embeddingIds, ?ct = Some ct)

            let missingEmbeddingIdsSet = missingEmbeddingIds |> Set.ofList

            let booksToFix =
                booksWithEmbeddings
                |> List.filter (fun b -> missingEmbeddingIdsSet.Contains b.OptionalEmbedding.Value)
                |> List.map (fun b -> b.BookId)

            if not booksToFix.IsEmpty then
                let! _ = bookService.ForceBulkRemoveEmbeddingsAsync(context, booksToFix, ?ct = Some ct)
                return ()
            else
                return ()
        }

    member this.CreateDistributionPointAsync
        (context: UserContext, distributionPoint: DistributionPoint, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct

            return!
                runInitAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    eventStore
                    messageSender
                    (DistributionPointAggregate distributionPoint)
                    (Some ct)
                |> TaskResult.ignore
        }

    member this.AssignUserToDistributionPointAsync
        (context: UserContext, id: DistributionPointId, userId: UserId, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManagerForDistributionPoint context ct id
            let command = DistributionPointCommand.AddReferenceUser userId

            return!
                runAggregateCommandMdAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    id.Value
                    eventStore
                    messageSender
                    context.Metadata
                    command
                    (Some ct)
                |> TaskResult.ignore
        }

    member this.UnassignUserFromDistributionPointAsync
        (context: UserContext, id: DistributionPointId, userId: UserId, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManagerForDistributionPoint context ct id
            let command = DistributionPointCommand.RemoveReferenceUser userId

            return!
                runAggregateCommandMdAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    id.Value
                    eventStore
                    messageSender
                    context.Metadata
                    command
                    (Some ct)
                |> TaskResult.ignore
        }

    member this.UpdateDistributionPointInfoAsync
        (context: UserContext, id: DistributionPointId, info: Info, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManagerForDistributionPoint context ct id

            let command = DistributionPointCommand.UpdateInfo info

            return!
                runAggregateCommandMdAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    id.Value
                    eventStore
                    messageSender
                    context.Metadata
                    command
                    (Some ct)
                |> TaskResult.ignore
        }

    member this.RenameDistributionPointAsync
        (context: UserContext, id: DistributionPointId, name: NonEmptyName, ?ct: CancellationToken)
        =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManagerForDistributionPoint context ct id
            let command = DistributionPointCommand.Rename name

            return!
                runAggregateCommandMdAsync<DistributionPointAggregate, DistributionPointEvent, string>
                    id.Value
                    eventStore
                    messageSender
                    context.Metadata
                    command
                    (Some ct)
                |> TaskResult.ignore
        }

    member this.PurgeDuplicatedVectorsAsync(context: UserContext, ?ct) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let! allPairs = vectorDbService.ReadAllEmbeddingIdsWithBookIdsAsync(tenantId, ?ct = Some ct)

            let duplicates =
                allPairs
                |> Seq.groupBy snd // Group by BookId
                |> Seq.filter (fun (_, group) -> Seq.length group > 1)
                |> Seq.toList

            for (bookId, group) in duplicates do
                let! book = bookService.GetBookAsync(context, bookId, ?ct = Some ct)

                match book.OptionalEmbedding with
                | None ->
                    // Link to the first one and remove others
                    let firstEmbeddingId, _ = Seq.head group
                    let others = Seq.tail group |> Seq.map fst |> Seq.toList
                    let! _ = bookService.EmbedDescriptionAsync(context, bookId, firstEmbeddingId, ?ct = Some ct)

                    if not others.IsEmpty then
                        let! _ = vectorDbService.RemoveEmbeddingsAsync(others, ?ct = Some ct)
                        ()
                | Some embeddingId ->
                    // Remove all except the one pointed by OptionalEmbedding
                    let toRemove =
                        group |> Seq.map fst |> Seq.filter (fun id -> id <> embeddingId) |> Seq.toList

                    if not toRemove.IsEmpty then
                        let! _ = vectorDbService.RemoveEmbeddingsAsync(toRemove, ?ct = Some ct)
                        ()

            return ()
        }

    member this.RecoverAggregateStreamAsync(context: UserContext, aggregateType: string, aggregateId: Guid, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct

            let normalizedType = aggregateType.Trim().ToLowerInvariant()
            let reportResult =
                match normalizedType with
                | "book" ->
                    sanitizeAggregateStream<BookAggregate, BookEvent, string> eventStore aggregateId BookEvent.NoOp None
                | "author" ->
                    sanitizeAggregateStream<AuthorAggregate, AuthorEvent, string> eventStore aggregateId AuthorEvent.NoOp None
                | "editor" ->
                    sanitizeAggregateStream<EditorAggregate, EditorEvent, string> eventStore aggregateId EditorEvent.NoOp None
                | "distributionpoint" ->
                    sanitizeAggregateStream<DistributionPointAggregate, DistributionPointEvent, string> eventStore aggregateId DistributionPointEvent.NoOp None
                | "loan" ->
                    sanitizeAggregateStream<LoanAggregate, LoanEvent, string> eventStore aggregateId LoanEvent.NoOp None
                | "reservation" ->
                    sanitizeAggregateStream<ReservationAggregate, ReservationEvent, string> eventStore aggregateId ReservationEvent.NoOp None
                | "review" ->
                    sanitizeAggregateStream<ReviewAggregate, ReviewEvent, string> eventStore aggregateId ReviewEvent.NoOp None
                | "user" ->
                    sanitizeAggregateStream<User, UserEvent, string> eventStore aggregateId UserEvent.NoOp None
                | "tenant" ->
                    sanitizeAggregateStream<TenantAggregate, TenantEvent, string> eventStore aggregateId TenantEvent.NoOp None
                | "mailqueue" ->
                    sanitizeAggregateStream<MailQueue, MailQueueEvent, string> eventStore aggregateId MailQueueEvent.NoOp None
                | _ ->
                    Error $"Unsupported aggregate type '{aggregateType}'"

            let! report = reportResult
            let summary =
                if report.IsClean then
                    $"Aggregate {aggregateType} {aggregateId} stream was clean. No patches needed."
                else
                    let actionsCount = report.Actions.Length
                    $"Aggregate {aggregateType} {aggregateId} healed successfully with {actionsCount} NoOp patch(es)."
            return summary
        }

    member this.RecoverAllAggregatesAsync(context: UserContext, aggregateType: string, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            do! checkIsGlobalAdminOrTenantManager context ct

            let normalizedType = aggregateType.Trim().ToLowerInvariant()
            let reportsResult =
                match normalizedType with
                | "book" ->
                    sanitizeAllAggregates<BookAggregate, BookEvent, string> eventStore BookEvent.NoOp None
                | "author" ->
                    sanitizeAllAggregates<AuthorAggregate, AuthorEvent, string> eventStore AuthorEvent.NoOp None
                | "editor" ->
                    sanitizeAllAggregates<EditorAggregate, EditorEvent, string> eventStore EditorEvent.NoOp None
                | "distributionpoint" ->
                    sanitizeAllAggregates<DistributionPointAggregate, DistributionPointEvent, string> eventStore DistributionPointEvent.NoOp None
                | "loan" ->
                    sanitizeAllAggregates<LoanAggregate, LoanEvent, string> eventStore LoanEvent.NoOp None
                | "reservation" ->
                    sanitizeAllAggregates<ReservationAggregate, ReservationEvent, string> eventStore ReservationEvent.NoOp None
                | "review" ->
                    sanitizeAllAggregates<ReviewAggregate, ReviewEvent, string> eventStore ReviewEvent.NoOp None
                | "user" ->
                    sanitizeAllAggregates<User, UserEvent, string> eventStore UserEvent.NoOp None
                | "tenant" ->
                    sanitizeAllAggregates<TenantAggregate, TenantEvent, string> eventStore TenantEvent.NoOp None
                | "mailqueue" ->
                    sanitizeAllAggregates<MailQueue, MailQueueEvent, string> eventStore MailQueueEvent.NoOp None
                | _ ->
                    Error $"Unsupported aggregate type '{aggregateType}'"

            let! reports = reportsResult
            let healedCount = reports |> List.filter (fun r -> not r.IsClean) |> List.length
            return $"Processed {reports.Length} {aggregateType} aggregates; healed {healedCount} streams."
        }

    interface IAdminServices with
        member this.PurgeVectorsReferringDroppedBooksAsync(context, ?ct) =
            this.PurgeVectorsReferringDroppedBooksAsync(context, ?ct = ct)

        member this.AdjustBookStatesReferringMissingEmbeddingsAsync(context, ?ct) =
            this.AdjustBookStatesReferringMissingEmbeddingsAsync(context, ?ct = ct)

        member this.AssignUserToDistributionPointAsync(context, distributionPointId, userId, ?ct) =
            this.AssignUserToDistributionPointAsync(context, distributionPointId, userId, ?ct = ct)

        member this.UnassignUserFromDistributionPointAsync(context, distributionPointId, userId, ?ct) =
            this.UnassignUserFromDistributionPointAsync(context, distributionPointId, userId, ?ct = ct)

        member this.UpdateDistributionPointInfoAsync(context, distributionPointId, info, ?ct) =
            this.UpdateDistributionPointInfoAsync(context, distributionPointId, info, ?ct = ct)

        member this.RenameDistributionPointAsync(context, distributionPointId, name, ?ct) =
            this.RenameDistributionPointAsync(context, distributionPointId, name, ?ct = ct)

        member this.PurgeDuplicatedVectorsAsync(context, ?ct) =
            this.PurgeDuplicatedVectorsAsync(context, ?ct = ct)

        member this.RecoverAggregateStreamAsync(context, aggregateType, aggregateId, ?ct) =
            this.RecoverAggregateStreamAsync(context, aggregateType, aggregateId, ?ct = ct)

        member this.RecoverAllAggregatesAsync(context, aggregateType, ?ct) =
            this.RecoverAllAggregatesAsync(context, aggregateType, ?ct = ct)
