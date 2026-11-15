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
open BookLibrary.Shared.Commons
open BookLibrary.Shared.Details
open BookLibrary.Shared.Formats
open BookLibrary.Details.Details
open Microsoft.Extensions.Configuration
open Microsoft.AspNetCore.Identity
open blazorBookLibrary.Data
open BookLibrary.Utils
open Microsoft.Extensions.DependencyInjection
open FsToolkit.ErrorHandling
open System.Runtime.InteropServices

type DataExportService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        bookViewerAsync: AggregateViewerAsync2<Book>,
        authorViewerAsync: AggregateViewerAsync2<Author>,
        editorViewerAsync: AggregateViewerAsync2<Editor>,
        reservationViewerAsync: AggregateViewerAsync2<Reservation>,
        loanViewerAsync: AggregateViewerAsync2<Loan>,
        userViewerAsync: AggregateViewerAsync2<User>,
        tenantViewerAsync: AggregateViewerAsync2<Tenant>,
        userTenantResolverService: IUserTenantResolverService,
        bookService: IBookService,
        authorService: IAuthorService,
        detailsService: IDetailsService,
        googleBooksService: IBooksMetadataSearchService,
        authorsSearchService: IAuthorsSearchService,
        textEmbeddingService: ITextEmbeddingService,
        vectorDbService: IVectorDbService,
        catalogImportService: ICatalogImportService,
        notificationService: INotificationService
    ) =

    new
        (
            eventStore: IEventStore<string>,
            messageSenders: MessageSenders,
            bookViewerAsync: AggregateViewerAsync2<Book>,
            authorViewerAsync: AggregateViewerAsync2<Author>,
            editorViewerAsync: AggregateViewerAsync2<Editor>,
            reservationViewerAsync: AggregateViewerAsync2<Reservation>,
            loanViewerAsync: AggregateViewerAsync2<Loan>,
            userViewerAsync: AggregateViewerAsync2<User>,
            tenantViewerAsync: AggregateViewerAsync2<Tenant>,
            userTenantResolverService: IUserTenantResolverService,
            bookService: IBookService,
            authorService: IAuthorService,
            detailsService: IDetailsService,
            googleBooksService: IBooksMetadataSearchService,
            authorsSearchService: IAuthorsSearchService,
            textEmbeddingService: ITextEmbeddingService,
            vectorDbService: IVectorDbService,
            catalogImportService: ICatalogImportService
        ) =
        DataExportService(
            eventStore,
            messageSenders,
            bookViewerAsync,
            authorViewerAsync,
            editorViewerAsync,
            reservationViewerAsync,
            loanViewerAsync,
            userViewerAsync,
            tenantViewerAsync,
            userTenantResolverService,
            bookService,
            authorService,
            detailsService,
            googleBooksService,
            authorsSearchService,
            textEmbeddingService,
            vectorDbService,
            catalogImportService,
            null
        )

    new
        (
            eventStore: IEventStore<string>,
            messageSenders: MessageSenders,
            bookViewerAsync: AggregateViewerAsync2<Book>,
            authorViewerAsync: AggregateViewerAsync2<Author>,
            editorViewerAsync: AggregateViewerAsync2<Editor>,
            reservationViewerAsync: AggregateViewerAsync2<Reservation>,
            loanViewerAsync: AggregateViewerAsync2<Loan>,
            userViewerAsync: AggregateViewerAsync2<User>,
            tenantViewerAsync: AggregateViewerAsync2<Tenant>,
            userTenantResolverService: IUserTenantResolverService,
            bookService: IBookService,
            authorService: IAuthorService,
            detailsService: IDetailsService,
            googleBooksService: IBooksMetadataSearchService,
            authorsSearchService: IAuthorsSearchService,
            textEmbeddingService: ITextEmbeddingService,
            vectorDbService: IVectorDbService
        ) =
        DataExportService(
            eventStore,
            messageSenders,
            bookViewerAsync,
            authorViewerAsync,
            editorViewerAsync,
            reservationViewerAsync,
            loanViewerAsync,
            userViewerAsync,
            tenantViewerAsync,
            userTenantResolverService,
            bookService,
            authorService,
            detailsService,
            googleBooksService,
            authorsSearchService,
            textEmbeddingService,
            vectorDbService,
            null,
            null
        )

    [<ActivatorUtilitiesConstructor>]
    new
        (
            secretsReader: SecretsReader,
            userTenantResolverService: IUserTenantResolverService,
            bookService: IBookService,
            authorService: IAuthorService,
            detailsService: IDetailsService,
            googleBooksService: IBooksMetadataSearchService,
            authorsSearchService: IAuthorsSearchService,
            textEmbeddingService: ITextEmbeddingService,
            vectorDbService: IVectorDbService,
            catalogImportService: ICatalogImportService,
            notificationService: INotificationService
        ) =
        let connectionString = secretsReader.GetBookLibraryConnectionString()
        let eventStore = PgStorage.PgEventStore connectionString
        let messageSenders = MessageSenders.NoSender

        let bookViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Book, BookEvent, string> eventStore

        let authorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Author, AuthorEvent, string> eventStore

        let editorViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Editor, EditorEvent, string> eventStore

        let reservationViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Reservation, ReservationEvent, string> eventStore

        let loanViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Loan, LoanEvent, string> eventStore

        let userViewerAsync =
            getAggregateStorageFreshStateViewerAsync<User, UserEvent, string> eventStore

        let tenantViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Tenant, TenantEvent, string> eventStore

        let reviewViewerAsync =
            getAggregateStorageFreshStateViewerAsync<Review, ReviewEvent, string> eventStore

        DataExportService(
            eventStore,
            messageSenders,
            bookViewerAsync,
            authorViewerAsync,
            editorViewerAsync,
            reservationViewerAsync,
            loanViewerAsync,
            userViewerAsync,
            tenantViewerAsync,
            userTenantResolverService,
            bookService,
            authorService,
            detailsService,
            googleBooksService,
            authorsSearchService,
            textEmbeddingService,
            vectorDbService,
            catalogImportService,
            notificationService
        )

    interface IDataExportService with
        member this.ExportAllBooksAsync(context, exportFormat, ?ct) =
            taskResult {
                let ct = defaultArg ct CancellationToken.None
                let! allBooks = bookService.GetAllAsync(context, ct = ct)
                let bookIds = allBooks |> List.map _.BookId

                let! bookDetails =
                    bookIds
                    |> List.traverseTaskResultM (fun bookId -> detailsService.GetBookDetailsAsync(context, bookId, ct))

                match exportFormat with
                | Json ->
                    let exportData =
                        bookDetails
                        |> List.map (fun bd ->
                            {|
                                Id = bd.Book.BookId.Value
                                Title = bd.Book.Title.Value
                                Authors = bd.Authors |> List.map (fun a -> a.Name.Value)
                                Isbn = bd.Book.Isbn.Value
                                Year = bd.Book.Year.Value
                                Description = bd.Book.Description
                                Availability = bd.Book.Availability.ToString()
                                MainCategory = bd.Book.MainCategory.ToString()
                                AdditionalCategories = bd.Book.AdditionalCategories |> List.map (fun c -> c.ToString())
                                Tags = bd.Book.Tags |> List.map (fun t -> t.TagName)
                                Languages = bd.Book.Languages |> List.map (fun l -> l.Name)
                                ImageUrl = bd.Book.ImageUrl |> Option.map string
                            |})

                    let formattedJsonOptions = System.Text.Json.JsonSerializerOptions(jsonOptions, WriteIndented = true)
                    let json = System.Text.Json.JsonSerializer.Serialize(exportData, formattedJsonOptions)
                    return json
                | Csv ->
                    let header = "Id,Title,Isbn,Year,Availability,MainCategory"

                    let rows =
                        bookDetails
                        |> List.map (fun bd ->
                            let b = bd.Book

                            sprintf
                                "%s,\"%s\",%s,%d,%s,%s"
                                (b.BookId.Value.ToString())
                                (b.Title.Value.Replace("\"", "\"\""))
                                (b.Isbn.Value)
                                (b.Year.Value)
                                (b.Availability.ToString())
                                (b.MainCategory.ToString()))

                    let csv = String.Join("\n", header :: rows)
                    return csv
                | BibTex ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatBibTexBulk itemsWithPublishers
                | SchemaOrg ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatSchemaOrgGraph itemsWithPublishers
                | DublinCore ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatDublinCoreBulk itemsWithPublishers
                | MarcXml ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatMarcXmlBulk itemsWithPublishers
                | Mods ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatModsBulk itemsWithPublishers
                | Onix ->
                    let editorIds = bookDetails |> List.choose (fun bd -> bd.Book.Editor) |> List.distinct
                    let! editors =
                        editorIds
                        |> List.traverseTaskResultM (fun edId ->
                            editorViewerAsync (Some ct) edId.Value |> TaskResult.map snd)
                    let editorMap = editors |> List.map (fun e -> e.EditorId, e.Name.Value) |> Map.ofList
                    let itemsWithPublishers =
                        bookDetails
                        |> List.map (fun bd ->
                            let publisher = bd.Book.Editor |> Option.bind (fun id -> Map.tryFind id editorMap)
                            bd, publisher)
                    return FormatSerializers.formatOnixBulk itemsWithPublishers
            }

        member this.ImportFromIsbns
            (
                context: UserContext,
                isbns: List<Isbn>,
                preventDuplicates: bool,
                generateUnknownAuthors: bool,
                generateEmbeddings: bool,
                generateMissingDescriptions: bool,
                progress: IProgress<ImportProgress>,
                ct: CancellationToken
            ) =
            task {
                let progressReporter = Option.ofObj progress
                let details = System.Collections.Generic.List<ImportItemDetail>()
                let total = List.length isbns
                let startTime = DateTime.UtcNow

                let! tenantIdResult = userTenantResolverService.GetTenantForUserAsync(context, ct)

                match tenantIdResult with
                | Error e -> return Error e
                | Ok tenantId ->
                    let embeddingGenerationHalted = ref false
                    let descriptionGenerationHalted = ref false
                    let embeddingsCreatedCount = ref 0
                    try
                        for i in 0 .. total - 1 do
                            let isbn = isbns.[i]

                            let reportProgress label =
                                match progressReporter with
                                | Some p ->
                                    let processed = i
                                    let elapsed = DateTime.UtcNow - startTime

                                    let remainingTime =
                                        if processed > 0 then
                                            let avgTicksPerItem = elapsed.Ticks / int64 processed
                                            let remainingItems = total - processed
                                            Some(TimeSpan.FromTicks(avgTicksPerItem * int64 remainingItems))
                                        else
                                            None

                                    p.Report(
                                        { Current = processed
                                          Total = total
                                          EstimatedRemainingTime = remainingTime
                                          CurrentItemLabel = label }
                                    )
                                | None -> ()

                            reportProgress (Some(sprintf "Processing %s..." isbn.Value))
                            do! Task.Delay(1000, ct)

                            let mutable itemTitle = None

                            let! bookImportResult =
                                taskResult {
                                    let! skip =
                                        if preventDuplicates then
                                            task {
                                                let! existingResult =
                                                    bookService.SearchByIsbnAsync(context, isbn, ct = ct)

                                                match existingResult with
                                                | Ok l -> return Ok(not (List.isEmpty l))
                                                | Error e -> return Error e
                                            }
                                        else
                                            Task.FromResult(Ok false)

                                    if skip then
                                        return! Error "Duplicate"
                                    else
                                        let mutable lookupRes: GoogleBookMetadata option = None
                                        let mutable retries = 3
                                        let mutable doneLoop = false
                                        while not doneLoop do
                                            let! (res: Result<GoogleBookMetadata option, string>) =
                                                googleBooksService.LookupByIsbnAsync(context, isbn.Value, ct = ct)
                                                |> Task.map Ok
                                            match res with
                                            | Error e when e.Contains("503") && retries > 0 ->
                                                retries <- retries - 1
                                                do! Task.Delay(5000, ct)
                                            | Ok metadataOpt ->
                                                lookupRes <- metadataOpt
                                                doneLoop <- true
                                            | Error _ ->
                                                lookupRes <- None
                                                doneLoop <- true

                                        let (metadataOpt: GoogleBookMetadata option) = lookupRes

                                        match metadataOpt with
                                        | Some metadata ->
                                            itemTitle <- Some metadata.Title
                                            reportProgress (Some(sprintf "Processing '%s'..." metadata.Title))

                                            let! (coverImageOpt: string option) =
                                                googleBooksService.LookupCoverImageByIsbnWithOpenApiAndThenGoogleAsync(
                                                    context,
                                                    isbn,
                                                    ct = ct
                                                )
                                                |> Task.map (fun r ->
                                                    match r with
                                                    | Ok s -> Ok s
                                                    | _ -> Ok None)

                                            let imageUrl =
                                                coverImageOpt
                                                |> Option.bind (fun s ->
                                                    match Uri.TryCreate(s, UriKind.Absolute) with
                                                    | true, uri -> Some uri
                                                    | _ -> None)

                                            let authorsToProcess =
                                                Option.ofObj metadata.Authors
                                                |> Option.map List.ofSeq
                                                |> Option.defaultValue []

                                            let! authorIds =
                                                authorsToProcess
                                                |> List.traverseTaskResultM (fun authorName ->
                                                    taskResult {
                                                        let name = Name.New authorName

                                                        let! localAuthors =
                                                            authorService.SearchByNameAsync(context, name, ct = ct)

                                                        if not (List.isEmpty localAuthors) then
                                                            return Some localAuthors.[0].AuthorId
                                                        elif generateUnknownAuthors then
                                                            let! authorMeta =
                                                                authorsSearchService.LookupByNameAsync(
                                                                    context,
                                                                    authorName,
                                                                    ct = ct
                                                                )
                                                                |> Task.map (fun r ->
                                                                    match r with
                                                                    | Ok m -> Ok(Some m)
                                                                    | Error _ -> Ok None)

                                                            let! authorPic =
                                                                authorsSearchService
                                                                    .LookupImageUrlByNameAndThumbSizeAsync(
                                                                        context,
                                                                        authorName,
                                                                        ct = ct
                                                                    )
                                                                |> Task.map (fun r ->
                                                                    match r with
                                                                    | Ok s when not (String.IsNullOrEmpty s) ->
                                                                        match Uri.TryCreate(s, UriKind.Absolute) with
                                                                        | true, uri -> Ok(Some uri)
                                                                        | _ -> Ok None
                                                                    | _ -> Ok None)

                                                            let isni =
                                                                authorMeta
                                                                |> Option.bind (fun m -> m.Isni)
                                                                |> Option.bind (fun s ->
                                                                    match Isni.New s with
                                                                    | Ok i -> Some i
                                                                    | _ -> None)
                                                                |> Option.defaultValue Isni.EmptyIsni

                                                            let author =
                                                                Author.NewWithOptionalIsniAndImageUrl(
                                                                    tenantId,
                                                                    name,
                                                                    isni,
                                                                    ?imageUrl = authorPic
                                                                )

                                                            let! _ =
                                                                authorService.AddAuthorAsync(context, author, ct = ct)

                                                            return Some author.AuthorId
                                                        else
                                                            return None
                                                    })

                                            let finalAuthorIds = authorIds |> List.choose id

                                            let matchedCategories =
                                                Option.ofObj metadata.Categories
                                                |> Option.map List.ofSeq
                                                |> Option.defaultValue []
                                                |> List.map Category.New
                                                |> List.filter (fun c -> c <> Category.Other)

                                            let mainCategory =
                                                matchedCategories |> List.tryHead |> Option.defaultValue Category.Other

                                            let additionalCategories =
                                                if List.isEmpty matchedCategories then
                                                    []
                                                else
                                                    matchedCategories |> List.skip 1

                                            let year = metadata.Year |> Option.defaultValue 1 |> Year.New

                                            let! (description: string option) =
                                                match metadata.Description with
                                                | Some d when not (String.IsNullOrWhiteSpace d) ->
                                                    Task.FromResult(Some d)
                                                | _ when generateMissingDescriptions && not !descriptionGenerationHalted ->
                                                    task {
                                                        reportProgress (
                                                            Some(
                                                                sprintf
                                                                    "Generating AI description for '%s'..."
                                                                    metadata.Title
                                                            )
                                                        )

                                                        let bookMatch =
                                                            All(isbn.Value, metadata.Title, authorsToProcess)

                                                        let! genResult =
                                                            textEmbeddingService.GetBookDescriptionAsync(
                                                                context,
                                                                bookMatch,
                                                                ct
                                                            )

                                                        match genResult with
                                                        | Ok desc -> return Some desc
                                                        | Error e when (e.Contains("429") || e.Contains("quota") || e.Contains("limit") || e.Contains("503")) ->
                                                            descriptionGenerationHalted := true
                                                            return None
                                                        | Error _ -> return None
                                                    }
                                                | _ -> Task.FromResult(None)

                                            let book: Book =
                                                { TenantId = tenantId
                                                  BookId = BookId.New()
                                                  Title = Title.New metadata.Title
                                                  Papers = []
                                                  ImageUrl = imageUrl
                                                  Description = description
                                                  OptionalEmbedding = None
                                                  DistributionPoint = None
                                                  Availability = Availability.Circulating
                                                  Authors = finalAuthorIds
                                                  Translators = []
                                                  Languages = []
                                                  CurrentLoan = None
                                                  Editor = None
                                                  MainCategory = mainCategory
                                                  AdditionalCategories = additionalCategories
                                                  Tags = []
                                                  Year = year
                                                  Isbn = isbn
                                                  SbnCode = None
                                                  Sealed = Sealed.New(DateTime.UtcNow) }

                                            let! finalBook =
                                                task {
                                                    if generateEmbeddings && not !embeddingGenerationHalted then
                                                        reportProgress (Some(sprintf "Generating embedding for '%s'..." metadata.Title))
                                                        do! Task.Delay(250, ct)
                                                        let textToEmbed =
                                                            match book.Description with
                                                            | Some d when not (String.IsNullOrWhiteSpace d) ->
                                                                sprintf "%s %s" metadata.Title d
                                                            | _ -> metadata.Title

                                                        let mutable embeddingRes = Error "Not started"
                                                        let mutable retries = 1
                                                        let mutable doneLoop = false
                                                        while not doneLoop do
                                                            let! res =
                                                                textEmbeddingService.GetEmbeddingAsync(
                                                                    context,
                                                                    textToEmbed,
                                                                    ct = ct
                                                                )

                                                            match res with
                                                            | Error e when
                                                                (e.Contains("429")
                                                                 || e.Contains("quota")
                                                                 || e.Contains("limit")
                                                                 || e.Contains("503"))
                                                                && retries > 0
                                                                ->
                                                                retries <- retries - 1
                                                                do! Task.Delay(1000, ct)
                                                            | _ ->
                                                                embeddingRes <- res
                                                                doneLoop <- true

                                                        match embeddingRes with
                                                        | Ok embeddingResult ->
                                                            let embeddingId = EmbeddingDataId.New()

                                                            let! storeRes =
                                                                vectorDbService.StoreEmbeddingAsync(
                                                                    embeddingId,
                                                                    tenantId,
                                                                    book.BookId,
                                                                    embeddingResult,
                                                                    ct
                                                                )

                                                            match storeRes with
                                                            | Ok () ->
                                                                embeddingsCreatedCount := !embeddingsCreatedCount + 1
                                                                return
                                                                    { book with
                                                                        OptionalEmbedding = Some embeddingId }
                                                            | Error _ ->
                                                                return book
                                                        | Error e when (e.Contains("429") || e.Contains("quota") || e.Contains("limit") || e.Contains("503")) ->
                                                            embeddingGenerationHalted := true
                                                            return book
                                                        | Error _ ->
                                                            return book
                                                    else
                                                        return book
                                                }

                                            let! _ = bookService.AddBookAsync(context, finalBook, ct = ct)
                                            return ()
                                        | None -> return! Error "Metadata not found"
                                }

                            let detail =
                                match bookImportResult with
                                | Ok _ ->
                                    { Isbn = isbn
                                      Status = Success
                                      Title = itemTitle }
                                | Error "Duplicate" ->
                                    { Isbn = isbn
                                      Status = Duplicate
                                      Title = itemTitle }
                                | Error e ->
                                    { Isbn = isbn
                                      Status = Failure e
                                      Title = itemTitle }

                            details.Add(detail)
                    with :? OperationCanceledException ->
                        for j in details.Count .. total - 1 do
                            details.Add(
                                { Isbn = isbns.[j]
                                  Status = Interrupted
                                  Title = None }
                            )

                    let detailsList = details |> Seq.toList

                    let successCount =
                        detailsList
                        |> List.filter (fun d ->
                            match d.Status with
                            | Success -> true
                            | _ -> false)
                        |> List.length

                    let failureCount =
                        detailsList
                        |> List.filter (fun d ->
                            match d.Status with
                            | Failure _ -> true
                            | _ -> false)
                        |> List.length

                    let duplicateCount =
                        detailsList
                        |> List.filter (fun d ->
                            match d.Status with
                            | Duplicate -> true
                            | _ -> false)
                        |> List.length

                    let interruptedCount =
                        detailsList
                        |> List.filter (fun d ->
                            match d.Status with
                            | Interrupted -> true
                            | _ -> false)
                        |> List.length

                    let summary =
                        { Details = detailsList
                          TotalProcessed = total
                          SuccessCount = successCount
                          FailureCount = failureCount
                          DuplicateCount = duplicateCount
                          InterruptedCount = interruptedCount }

                    let notifServiceOpt =
                        if isNull (box notificationService) then None
                        else Some notificationService

                    match notifServiceOpt, context.UserId with
                    | Some notifService, Some userId ->
                        let title =
                            if interruptedCount > 0 then "Book Import Interrupted"
                            elif !embeddingGenerationHalted then "Book Import Finished (Embeddings Paused)"
                            else "Book Import Finished"
                        let content =
                            if interruptedCount > 0 then
                                $"Import was cancelled/interrupted. {successCount} books were imported."
                            elif !embeddingGenerationHalted then
                                $"Import completed: {successCount} books imported. Vector embeddings generation was paused after {!embeddingsCreatedCount} embeddings due to rate limits."
                            elif generateEmbeddings then
                                $"Import completed: {successCount} books imported with {!embeddingsCreatedCount} vector embeddings generated."
                            else
                                $"Import completed: {successCount} books imported."
                        let notification = Notification.New(userId, title, content, "/books-manager")
                        let! _ = notifService.CreateNotificationAsync(context, notification, ct = ct)
                        ()
                    | _ -> ()

                    return Ok summary
            }

        member this.ImportFromFormatAsync
            (
                context: UserContext,
                payload: string,
                format: ExportFormat,
                preventDuplicates: bool,
                generateUnknownAuthors: bool,
                generateEmbeddings: bool,
                generateMissingDescriptions: bool,
                createMissingPublishers: bool,
                enrichMissingMetadataViaIsbn: bool,
                progress: IProgress<ImportProgress>,
                ct: CancellationToken
            ) =
            task {
                let options: CatalogImportOptions =
                    {
                        PreventDuplicates = preventDuplicates
                        CreateMissingAuthors = generateUnknownAuthors
                        EnrichAuthorsWithIsniAndPhoto = generateUnknownAuthors
                        CreateMissingPublishers = createMissingPublishers
                        GenerateMissingDescriptions = generateMissingDescriptions
                        GenerateEmbeddings = generateEmbeddings
                        EnrichMissingMetadataViaIsbn = enrichMissingMetadataViaIsbn
                        MaxBatchSize = Some 500
                    }
                if not (isNull (box catalogImportService)) then
                    return! catalogImportService.ImportCatalogAsync(context, payload, format, options, progress = progress, ct = ct)
                else
                    return Error "Catalog import service is not configured or available."
            }
