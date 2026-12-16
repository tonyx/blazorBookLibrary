namespace BookLibrary.Services

open System.Threading
open System
open Sharpino
open Sharpino.Cache
open FSharpPlus.Operators
open Sharpino.CommandHandler
open Sharpino.EventBroker
open Sharpino.Storage
open Sharpino.StateView

open BookLibrary.Domain
open FsToolkit.ErrorHandling

open BookLibrary.Shared.Details
open BookLibrary.Details.Details

open BookLibrary.Shared.Services
open BookLibrary.Shared.Commons
open BookLibrary.Utils

type AuthorService
    (
        eventStore: IEventStore<string>,
        messageSenders: MessageSenders,
        bookViewerAsync: AggregateViewerAsync2<BookAggregate>,
        authorViewerAsync: AggregateViewerAsync2<AuthorAggregate>,
        editorViewerAsync: AggregateViewerAsync2<EditorAggregate>,
        reservationViewerAsync: AggregateViewerAsync2<ReservationAggregate>,
        loanViewerAsync: AggregateViewerAsync2<LoanAggregate>,
        tenantViewerAsync: AggregateViewerAsync2<TenantAggregate>,
        userTenantResolverService: IUserTenantResolverService,
        secretsReader: SecretsReader
    ) =

    let checkIsGlobalAdminOrTenantManager (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManager tenant context
        }

    let checkCanManageTenant = Security.checkCanManageTenant tenantViewerAsync

    let checkIsGlobalAdminOrTenantManagerOrPublicTenant (context: UserContext) (ct: CancellationToken) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManagerOrPublicTenant tenant context
        }

    let checkIsGlobalAdminOrTenantManagerOrSelf (context: UserContext) (ct: CancellationToken) (userId: UserId) =
        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! tenant = tenantViewerAsync (ct |> Some) tenantId.Value |> TaskResult.map (fun (_, t) -> t.Value)
            return! Security.checkIsGlobalAdminOrTenantManagerOrSelf tenant context userId
        }

    member this.AddAuthorAsync(context: UserContext, author: Author, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkCanManageTenant context author.TenantId ct

            return! runInitAsync<AuthorAggregate, AuthorEvent, string> eventStore messageSenders (AuthorAggregate author) (Some ct)
        }

    member this.AddAuthorsAsync(context: UserContext, authors: list<Author>, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            for a in authors do
                do! checkCanManageTenant context a.TenantId ct

            return!
                runMultipleInitAsync<AuthorAggregate, AuthorEvent, string>
                    eventStore
                    messageSenders
                    (authors |> List.map AuthorAggregate |> Array.ofList)
                    (Some ct)
        }

    member this.GetAuthorAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        taskResult { return! authorViewerAsync ct authorId.Value |> TaskResult.map (fun (_, a) -> a.Value) }

    member private this.GetRefreshableAuthorDetailsAsync(context: UserContext, id: AuthorId, ?ct: CancellationToken) =
        let detailsBuilder =
            fun (ct: Option<CancellationToken>) ->
                let refresher =
                    fun (ct: Option<CancellationToken>) ->
                        taskResult {
                            let ct = defaultArg ct CancellationToken.None
                            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
                            let! author = authorViewerAsync (Some ct) id.Value |> TaskResult.map (fun (_, a) -> a.Value)

                            let! booksWithId =
                                StateView.getAllFilteredAggregateStatesAsync<BookAggregate, BookEvent, string>
                                    (fun book -> book.Value.TenantId = tenantId && (book.Value.Authors |> List.contains id))
                                    eventStore
                                    (Some ct)

                            let books = booksWithId |> List.ofSeq |> List.map (fun (_, b) -> b.Value)
                            do! author.TenantId = tenantId |> Result.ofBool "Tenant ids not matching"
                            return { Author = author; Books = books }
                        }

                taskResult {
                    let! authorDetails = refresher ct

                    return
                        { AuthorDetails = authorDetails
                          Refresher = refresher }
                        :> RefreshableAsync<RefreshableAuthorDetails>,
                        id.Value :: (authorDetails.Books |> List.map (fun book -> book.BookId.Value))
                }

        let key = DetailsCacheKey.OfType typeof<RefreshableAuthorDetails> id.Value
        StateView.getRefreshableDetailsTaskResultAsync<RefreshableAuthorDetails> (fun ct -> detailsBuilder ct) key ct

    member this.GetAuthorDetailsAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! refreshableAuthorDetails = this.GetRefreshableAuthorDetailsAsync(context, authorId, ct)
            return refreshableAuthorDetails.AuthorDetails
        }

    member this.GetAuthorBooksAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        taskResult {
            let ct = defaultArg ct CancellationToken.None
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let filter (book: BookAggregate) =
                book.Value.TenantId = tenantId && (book.Value.Authors |> List.contains authorId)

            let! booksWithId =
                StateView.getAllFilteredAggregateStatesAsync<BookAggregate, BookEvent, string> filter eventStore (Some ct)

            return booksWithId |> List.ofSeq |> List.map (fun (_, b) -> b.Value)
        }

    member this.GetAuthorsAsync(context: UserContext, ids: List<AuthorId>, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! authors = ids |> List.traverseTaskResultM (fun id -> this.GetAuthorAsync(context, id, ct))

            do!
                authors
                |> Seq.forall (fun a -> tenantId = a.TenantId)
                |> Result.ofBool "Tenant ids not matching"

            return authors
        }

    member this.RenameAsync(context: UserContext, authorId: AuthorId, newName: Name, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct

            let reamecommand = AuthorCommand.Rename(newName, DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    reamecommand
                    (Some ct)

            return! result
        }

    member this.UpdateIsniAsync(context: UserContext, authorId: AuthorId, isni: Isni, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let updateIsniCommand = AuthorCommand.UpdateIsni(isni, DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    updateIsniCommand
                    (Some ct)

            return! result
        }

    member this.UpdateBioAsync(context: UserContext, authorId: AuthorId, bio: string, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let updateBioCommand = AuthorCommand.UpdateBio(bio, DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    updateBioCommand
                    (Some ct)

            return! result
        }

    member this.UpdateWikipediaUriAsync
        (context: UserContext, authorId: AuthorId, wikipediaUri: Uri, ?ct: CancellationToken)
        =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct

            let updateWikipediaUriCommand =
                AuthorCommand.UpdateWikipediaUri(wikipediaUri, DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    updateWikipediaUriCommand
                    (Some ct)

            return! result
        }

    member this.RemoveWikipediaUriAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct

            let removeWikipediaUriCommand =
                AuthorCommand.RemoveWikipediaUri(DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    removeWikipediaUriCommand
                    (Some ct)

            return! result
        }

    member this.UpdateImageUrlAsync(context: UserContext, authorId: AuthorId, imageUrl: Uri, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let updateImageUrlCommand = AuthorCommand.UpdateImageUrl(imageUrl, DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    updateImageUrlCommand
                    (Some ct)

            return! result
        }

    member this.RemoveImageUrlAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let removeImageUrlCommand = AuthorCommand.RemoveImageUrl(DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    removeImageUrlCommand
                    (Some ct)

            return! result
        }

    member this.SealAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let sealCommand = AuthorCommand.Seal(DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    sealCommand
                    (Some ct)

            return! result
        }

    member this.UnsealAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let unsealCommand = AuthorCommand.Unseal(DateTime.UtcNow)

            let result =
                runAggregateCommandMdAsync<AuthorAggregate, AuthorEvent, string>
                    authorId.Value
                    eventStore
                    messageSenders
                    context.Metadata
                    unsealCommand
                    (Some ct)

            return! result
        }

    member this.RemoveAuthorAsync(context: UserContext, authorId: AuthorId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! author = this.GetAuthorAsync(context, authorId, ct)
            do! checkCanManageTenant context author.TenantId ct
            let! authorsBooks = this.GetAuthorBooksAsync(context, authorId, ct)
            let! books = this.GetAuthorBooksAsync(context, authorId, ct)
            do! books.IsEmpty |> Result.ofBool "Cannot remove an author that has books"

            return!
                runDeleteAsync<AuthorAggregate, AuthorEvent, string>
                    eventStore
                    messageSenders
                    authorId.Value
                    (fun _ -> authorsBooks.Length = 0)
                    (Some ct)
        }

    member this.GetAllAuthorsAsync(context: UserContext, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)
            let! authorsWithId = getAllAggregateStatesAsync<AuthorAggregate, AuthorEvent, string> eventStore (Some ct)

            return
                authorsWithId
                |> List.ofSeq
                |> List.map (fun (_, a) -> a.Value)
                |> List.filter (fun a -> tenantId = a.TenantId)
        }

    member this.GetAllAuthorsOfTenantAsync(context: UserContext, tenantId: TenantId, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            do! checkIsGlobalAdminOrTenantManager context ct

            let! authorsWithId =
                getAllFilteredAggregateStatesAsync<AuthorAggregate, AuthorEvent, string>
                    (fun a -> a.Value.TenantId = tenantId)
                    eventStore
                    (Some ct)

            return authorsWithId |> List.ofSeq |> List.map (fun (_, a) -> a.Value)
        }


    member this.GetAllAuthorsFilteredByName(context: UserContext, name: Name, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let filter (authorAgg: AuthorAggregate) =
                let author = authorAgg.Value
                tenantId = author.TenantId
                && author.Name.Value.Contains(name.Value, StringComparison.OrdinalIgnoreCase)

            let! authorsWithId =
                getAllFilteredAggregateStatesAsync<AuthorAggregate, AuthorEvent, string> filter eventStore (Some ct)

            return
                authorsWithId
                |> List.ofSeq
                |> List.map (fun (_, a) -> a.Value)
                |> List.filter (fun a -> tenantId = a.TenantId)
        }

    member this.AutocompleteAsync(context: UserContext, query: string, ?limit: int, ?ct: CancellationToken) =
        let limit = defaultArg limit 8
        let ct = defaultArg ct CancellationToken.None
        taskResult {
            if String.IsNullOrWhiteSpace query || query.Trim().Length < 2 then
                return []
            else
                let! authors = this.GetAllAuthorsFilteredByName(context, Name.New(query.Trim()), ct)
                return authors |> Seq.truncate limit |> List.ofSeq
        }


    member this.GetAllAuthorsFilteredByIsni(context: UserContext, isni: Isni, ?ct: CancellationToken) =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let filter (authorAgg: AuthorAggregate) =
                let author = authorAgg.Value
                tenantId = author.TenantId
                && author.Isni.Value.Contains(isni.Value, StringComparison.OrdinalIgnoreCase)

            let! authorsWithId =
                getAllFilteredAggregateStatesAsync<AuthorAggregate, AuthorEvent, string> filter eventStore (Some ct)

            return
                authorsWithId
                |> List.ofSeq
                |> List.map (fun (_, a) -> a.Value)
                |> List.filter (fun a -> tenantId = a.TenantId)
        }

    member this.GetAllAuthorsFilteredByIsniAndName
        (context: UserContext, isni: Isni, name: Name, ?ct: CancellationToken)
        =
        let ct = defaultArg ct CancellationToken.None

        taskResult {
            let! tenantId = userTenantResolverService.GetTenantForUserAsync(context, ct)

            let filter (authorAgg: AuthorAggregate) =
                let author = authorAgg.Value
                tenantId = author.TenantId
                && (author.Isni.Value.Contains(isni.Value, StringComparison.OrdinalIgnoreCase)
                    || author.Name.Value.Contains(name.Value, StringComparison.OrdinalIgnoreCase))

            let! authorsWithId =
                getAllFilteredAggregateStatesAsync<AuthorAggregate, AuthorEvent, string> filter eventStore (Some ct)

            return
                authorsWithId
                |> List.ofSeq
                |> List.map (fun (_, a) -> a.Value)
                |> List.filter (fun a -> tenantId = a.TenantId)
        }

    new
        (
            eventStore: IEventStore<string>,
            secretsReader: SecretsReader,
            userTenantResolverService: IUserTenantResolverService
        ) =
        AuthorService(
            eventStore,
            MessageSenders.NoSender,
            getAggregateStorageFreshStateViewerAsync<BookAggregate, BookEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<AuthorAggregate, AuthorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<EditorAggregate, EditorEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<ReservationAggregate, ReservationEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<LoanAggregate, LoanEvent, string> eventStore,
            getAggregateStorageFreshStateViewerAsync<TenantAggregate, TenantEvent, string> eventStore,
            userTenantResolverService,
            secretsReader
        )

    new(secretsReader: SecretsReader, userTenantResolverService: IUserTenantResolverService) =
        AuthorService(
            PgStorage.PgEventStore(secretsReader.GetBookLibraryConnectionString()),
            secretsReader,
            userTenantResolverService
        )

    interface IAuthorService with
        member this.AddAuthorAsync(context, author: Author, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.AddAuthorAsync(context, author, ct)

        member this.AddAuthorsAsync(context, authors: list<Author>, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.AddAuthorsAsync(context, authors, ct)

        member this.GetAuthorAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAuthorAsync(context, authorId, ct)

        member this.GetAuthorDetailsAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAuthorDetailsAsync(context, authorId, ct)

        member this.GetAuthorsAsync(context, ids: List<AuthorId>, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAuthorsAsync(context, ids, ct)

        member this.GetAuthorBooksAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAuthorBooksAsync(context, authorId, ct)

        member this.RenameAsync(context, authorId: AuthorId, newName: Name, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RenameAsync(context, authorId, newName, ct)

        member this.RemoveAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveAuthorAsync(context, authorId, ct)

        member this.UpdateIsniAsync(context, authorId: AuthorId, isni: Isni, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.UpdateIsniAsync(context, authorId, isni, ct)

        member this.UpdateBioAsync(context, authorId: AuthorId, bio: string, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.UpdateBioAsync(context, authorId, bio, ct)

        member this.UpdateWikipediaUriAsync(context, authorId: AuthorId, wikipediaUri: Uri, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.UpdateWikipediaUriAsync(context, authorId, wikipediaUri, ct)

        member this.RemoveWikipediaUriAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveWikipediaUriAsync(context, authorId, ct)

        member this.UpdateImageUrlAsync(context, authorId: AuthorId, imageUrl: Uri, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.UpdateImageUrlAsync(context, authorId, imageUrl, ct)

        member this.RemoveImageUrlAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.RemoveImageUrlAsync(context, authorId, ct)

        member this.SealAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.SealAsync(context, authorId, ct)

        member this.UnsealAsync(context, authorId: AuthorId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.UnsealAsync(context, authorId, ct)

        member this.GetAllAsync(context, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAllAuthorsAsync(context, ct)

        member this.GetAllAuthorsOfTenantAsync(context, tenantId: TenantId, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAllAuthorsOfTenantAsync(context, tenantId, ct)

        member this.SearchByNameAsync(context, name: Name, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAllAuthorsFilteredByName(context, name, ct)

        member this.SearchByIsniAsync(context, isni: Isni, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAllAuthorsFilteredByIsni(context, isni, ct)

        member this.SearchByIsniAndNameAsync(context, isni: Isni, name: Name, ?ct: CancellationToken) =
            let ct = defaultArg ct CancellationToken.None
            this.GetAllAuthorsFilteredByIsniAndName(context, isni, name, ct)

        member this.AutocompleteAsync(context, query, ?limit, ?ct) =
            let ct = defaultArg ct CancellationToken.None
            this.AutocompleteAsync(context, query, ?limit = limit, ct = ct)

