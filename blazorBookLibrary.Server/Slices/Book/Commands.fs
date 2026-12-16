
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Globalization

type BookCommand =
    | UpdateTitle of Title * DateTime
    | UpdateDescription of string * DateTime
    | RemoveDescription of DateTime
    | EmbedDescription of EmbeddingDataId * DateTime
    | RemoveEmbedding of DateTime
    | ForceRemoveEmbedding 
    | UpdateAuthors of list<AuthorId> * DateTime
    | UpdateEditor of EditorId * DateTime
    | UpdateYear of Year * DateTime
    | UpdateIsbn of Isbn * DateTime
    | UpdateSbnCode of SbnCode
    | UnsetSbnCode
    | AddAuthor of AuthorId * DateTime
    | AddAuthors of List<AuthorId> * DateTime
    | RemoveAuthor of AuthorId * DateTime
    | AddTranslator of AuthorId * DateTime
    | RemoveTranslator of AuthorId * DateTime
    | AddLanguage of CultureInfo * DateTime
    | RemoveLanguage of CultureInfo * DateTime
    | SetCurrentLoan of LoanId * DateTime
    | SetCurrentLoanFromReservation of ReservationId * LoanId * DateTime
    | ReleaseLoan of LoanId * DateTime
    | AddReservation of ReservationId * DateTime
    | RemoveReservation of ReservationId * DateTime
    | Seal of DateTime
    | Unseal of DateTime
    | ChangeMainCategory of Category * DateTime
    | AddAdditionalCategory of Category * DateTime
    | RemoveAdditionalCategory of Category * DateTime
    | ReplaceAdditionalCategories of List<Category> * DateTime

    | SetDistributionPoint of DistributionPointId * UserId * DateTime
    | UnsetDistributionPoint of UserId * DateTime

    | BulkUpdate of BulkBookEdit * DateTime

    | AddTag of Tag * DateTime
    | AddTags of List<Tag> * DateTime
    | RemoveTag of Tag * DateTime
    | RemoveTags of List<Tag> * DateTime
    | ClearTags of DateTime

    | SetImageUrl of Uri * DateTime
    | RemoveImageUrl of DateTime
    | SetAvailability of Availability * DateTime

    | AddPaper of Paper 
    | AddPapers of List<Paper>
    | RemovePaper of PaperId
    | SetPaperDescriptionAndEmbedding of PaperId * string option * EmbeddingDataId option * DateTime

    interface AggregateCommand<BookAggregate, BookEvent> with
        member this.Execute (bookAggregate: BookAggregate) =
            let book = bookAggregate.Value
            match this with
            | UpdateTitle (title, dateTime) ->
                book.UpdateTitle title dateTime
                |> Result.map (fun b -> (BookAggregate b, [TitleUpdated(title, dateTime)]))
            | UpdateDescription (description, dateTime) ->
                book.UpdateDescription description dateTime
                |> Result.map (fun b -> (BookAggregate b, [DescriptionUpdated(description, dateTime)]))
            | RemoveDescription dateTime ->
                book.RemoveDescription dateTime
                |> Result.map (fun b -> (BookAggregate b, [DescriptionRemoved(dateTime)]))
            | EmbedDescription (embeddingId, dateTime) ->
                book.EmbedDescription embeddingId dateTime
                |> Result.map (fun b -> (BookAggregate b, [DescriptionEmbedded(embeddingId, dateTime)]))
            | RemoveEmbedding dateTime ->
                book.RemoveEmbedding dateTime
                |> Result.map (fun b -> (BookAggregate b, [DescriptionEmbeddingRemoved(dateTime)]))
            | ForceRemoveEmbedding ->
                book.ForceRemoveEmbedding()
                |> Result.map (fun b -> (BookAggregate b, [DescriptionEmbeddingForceRemoved]))
            | UpdateAuthors (authors, dateTime) ->
                book.UpdateAuthors authors dateTime
                |> Result.map (fun b -> (BookAggregate b, [AuthorsUpdated(authors, dateTime)]))
            | UpdateEditor (editor, dateTime) ->
                book.UpdateEditor editor dateTime
                |> Result.map (fun b -> (BookAggregate b, [EditorUpdated(editor, dateTime)]))
            | UpdateYear (year, dateTime) ->
                book.UpdateYear year dateTime
                |> Result.map (fun b -> (BookAggregate b, [YearUpdated(year, dateTime)]))
            | UpdateIsbn (isbn, dateTime) ->
                book.UpdateIsbn isbn dateTime
                |> Result.map (fun b -> (BookAggregate b, [IsbnUpdated(isbn, dateTime)]))
            | UpdateSbnCode sbnCode ->
                book.UpdateSbnCode sbnCode
                |> Result.map (fun b -> (BookAggregate b, [SbnCodeUpdated(sbnCode)]))
            | UnsetSbnCode ->
                book.UnsetSbnCode()
                |> Result.map (fun b -> (BookAggregate b, [SbnCodeUnset]))
            | AddAuthor (authorId, dateTime) ->
                book.AddAuthor authorId dateTime
                |> Result.map (fun b -> (BookAggregate b, [AuthorAdded(authorId, dateTime)]))
            | AddAuthors (additionalAuthors, dateTime) ->
                book.AddAuthors additionalAuthors dateTime
                |> Result.map (fun b -> (BookAggregate b, [AuthorsAdded(additionalAuthors, dateTime)])) 
            | RemoveAuthor (authorId, dateTime) ->
                book.RemoveAuthor authorId dateTime
                |> Result.map (fun b -> (BookAggregate b, [AuthorRemoved(authorId, dateTime)]))
            | AddTranslator (translatorId, dateTime) ->
                book.AddTranslator translatorId dateTime
                |> Result.map (fun b -> (BookAggregate b, [TranslatorAdded(translatorId, dateTime)]))
            | RemoveTranslator (translatorId, dateTime) ->
                book.RemoveTranslator translatorId dateTime
                |> Result.map (fun b -> (BookAggregate b, [TranslatorRemoved(translatorId, dateTime)]))
            | AddLanguage (language, dateTime) ->
                book.AddLanguage language dateTime
                |> Result.map (fun b -> (BookAggregate b, [LanguageAdded(language, dateTime)]))
            | RemoveLanguage (language, dateTime) ->
                book.RemoveLanguage language dateTime
                |> Result.map (fun b -> (BookAggregate b, [LanguageRemoved(language, dateTime)]))
            | SetCurrentLoan (loanId, dateTime) ->
                book.SetCurrentLoan loanId dateTime
                |> Result.map (fun b -> (BookAggregate b, [CurrentLoanSet(loanId, dateTime)]))
            | SetCurrentLoanFromReservation (reservationId, loanId, dateTime) ->
                book.SetCurrentLoanFromReservation reservationId loanId dateTime
                |> Result.map (fun b -> (BookAggregate b, [CurrentLoanFromReservationSet(reservationId, loanId, dateTime)]))
            | ReleaseLoan (loanId, dateTime) ->
                book.ReleaseLoan loanId dateTime
                |> Result.map (fun b -> (BookAggregate b, [LoanReleased(loanId, dateTime)]))
            | AddReservation (reservationId, dateTime) ->
                Ok (bookAggregate, [ReservationAdded(reservationId, dateTime)])
            | RemoveReservation (reservationId, dateTime) ->
                Ok (bookAggregate, [ReservationRemoved(reservationId, dateTime)])
            | Seal dateTime ->
                book.Seal dateTime
                |> Result.map (fun b -> (BookAggregate b, [BookSealed(dateTime)]))
            | Unseal dateTime ->
                book.Unseal dateTime
                |> Result.map (fun b -> (BookAggregate b, [BookUnsealed(dateTime)]))
            | ChangeMainCategory (category, dateTime) ->
                book.ChangeMainCategory category dateTime
                |> Result.map (fun b -> (BookAggregate b, [MainCategoryChanged(category, dateTime)]))
            | AddAdditionalCategory (category, dateTime) ->
                book.AddAdditionalCategory category dateTime
                |> Result.map (fun b -> (BookAggregate b, [AdditionalCategoryAdded(category, dateTime)]))
            | RemoveAdditionalCategory (category, dateTime) ->
                book.RemoveAdditionalCategory category dateTime
                |> Result.map (fun b -> (BookAggregate b, [AdditionalCategoryRemoved(category, dateTime)]))
            | ReplaceAdditionalCategories (additionalCategories, dateTime) ->
                book.ReplaceAdditionalCategories additionalCategories dateTime
                |> Result.map (fun b -> (BookAggregate b, [AdditionalCategoriesReplaced(additionalCategories, dateTime)]))

            | SetDistributionPoint (distributionPoint, userId, dateTime) ->
                book.SetDistributionPoint distributionPoint userId dateTime
                |> Result.map (fun b -> (BookAggregate b, [DistributionPointSet(distributionPoint, userId, dateTime)]))
            | UnsetDistributionPoint (userId, dateTime) ->
                book.UnsetDistributionPoint userId dateTime
                |> Result.map (fun b -> (BookAggregate b, [DistributionPointUnset(userId, dateTime)]))

            | BulkUpdate (bulkBookEdit, dateTime) ->
                book.BulkUpdate bulkBookEdit dateTime
                |> Result.map (fun b -> (BookAggregate b, [BulkUpdated(bulkBookEdit, dateTime)]))

            | AddTag (tag, dateTime) ->
                book.AddTag tag dateTime
                |> Result.map (fun b -> (BookAggregate b, [TagAdded(tag, dateTime)]))
            | AddTags (tags, dateTime) ->
                book.AddTags tags dateTime
                |> Result.map (fun b -> (BookAggregate b, [TagsAdded(tags, dateTime)]))
            | RemoveTag (tag, dateTime) ->
                book.RemoveTag tag dateTime
                |> Result.map (fun b -> (BookAggregate b, [TagRemoved(tag, dateTime)]))
            | RemoveTags (tags, dateTime) ->
                book.RemoveTags tags dateTime
                |> Result.map (fun b -> (BookAggregate b, [TagsRemoved(tags, dateTime)]))
            | ClearTags dateTime ->
                book.ClearTags dateTime
                |> Result.map (fun b -> (BookAggregate b, [TagsCleared(dateTime)]))
            | SetImageUrl (imageUrl, dateTime) ->
                book.SetImageUrl imageUrl dateTime
                |> Result.map (fun b -> (BookAggregate b, [ImageUrlSet(imageUrl, dateTime)]))
            | RemoveImageUrl dateTime ->
                book.RemoveImageUrl dateTime
                |> Result.map (fun b -> (BookAggregate b, [ImageUrlRemoved(dateTime)]))
            | SetAvailability (availability, dateTime) ->
                book.SetAvailability availability dateTime
                |> Result.map (fun b -> (BookAggregate b, [AvailabilitySet(availability, dateTime)]))

            | AddPaper paper ->
                book.AddPaper paper
                |> Result.map (fun b -> (BookAggregate b, [PaperAdded(paper)]))
            | AddPapers papers ->
                book.AddPapers papers
                |> Result.map (fun b -> (BookAggregate b, [PapersAdded(papers)]))
            | RemovePaper paperId ->
                book.RemovePaper paperId
                |> Result.map (fun b -> (BookAggregate b, [PaperRemoved(paperId)]))
            | SetPaperDescriptionAndEmbedding (paperId, description, embeddingId, dateTime) ->
                book.SetPaperDescriptionAndEmbedding (paperId, description, embeddingId)
                |> Result.map (fun b -> (BookAggregate b, [PaperDescriptionAndEmbeddingSet(paperId, description, embeddingId, dateTime)]))

        member this.Undoer = None
