
namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json
open System.Globalization

type BookEvent =
    | NoOp
    | TitleUpdated of Title * DateTime
    | DescriptionUpdated of string * DateTime
    | DescriptionRemoved of DateTime
    | DescriptionEmbedded of EmbeddingDataId * DateTime
    | DescriptionEmbeddingRemoved of DateTime
    | DescriptionEmbeddingForceRemoved 
    | AuthorsUpdated of list<AuthorId> * DateTime
    | EditorUpdated of EditorId * DateTime
    | YearUpdated of Year * DateTime
    | IsbnUpdated of Isbn * DateTime
    | SbnCodeUpdated of SbnCode
    | SbnCodeUnset 
    | AuthorAdded of AuthorId * DateTime
    | AuthorsAdded of list<AuthorId> * DateTime
    | AuthorRemoved of AuthorId * DateTime
    | BookSealed of DateTime
    | BookUnsealed of DateTime
    | LoanReleased of LoanId * DateTime
    | TranslatorAdded of AuthorId * DateTime
    | TranslatorRemoved of AuthorId * DateTime
    | LanguageAdded of CultureInfo * DateTime
    | LanguageRemoved of CultureInfo * DateTime
    | CurrentLoanSet of LoanId * DateTime
    | CurrentLoanFromReservationSet of ReservationId * LoanId * DateTime
    | ReservationAdded of ReservationId * DateTime
    | ReservationRemoved of ReservationId * DateTime
    | MainCategoryChanged of Category * DateTime
    | AdditionalCategoryAdded of Category * DateTime
    | AdditionalCategoryRemoved of Category * DateTime
    | AdditionalCategoriesReplaced of List<Category> * DateTime

    | PaperAdded of Paper 
    | PapersAdded of List<Paper>
    | PaperRemoved of PaperId
    | PaperDescriptionAndEmbeddingSet of PaperId * string option * EmbeddingDataId option * DateTime

    | BulkUpdated of BulkBookEdit * DateTime

    | DistributionPointSet of DistributionPointId * UserId * DateTime
    | DistributionPointUnset of UserId * DateTime

    | TagAdded of Tag * DateTime
    | TagsAdded of List<Tag> * DateTime
    | TagRemoved of Tag * DateTime
    | TagsRemoved of List<Tag> * DateTime
    | TagsCleared of DateTime
    | ImageUrlSet of Uri * DateTime
    | ImageUrlRemoved of DateTime
    | AvailabilitySet of Availability * DateTime

    interface Event<BookAggregate> with
        member this.Process (bookAggregate: BookAggregate) : Result<BookAggregate, string> =
            let book = bookAggregate.Value
            match this with
            | NoOp -> Ok book
            | TitleUpdated (title, dateTime) ->
                book.UpdateTitle title dateTime
            | DescriptionUpdated (description, dateTime) ->
                book.UpdateDescription description dateTime
            | DescriptionRemoved dateTime ->
                book.RemoveDescription dateTime
            | DescriptionEmbedded (embeddingId, dateTime) ->
                book.EmbedDescription embeddingId dateTime
            | DescriptionEmbeddingRemoved dateTime ->
                book.RemoveEmbedding dateTime
            | DescriptionEmbeddingForceRemoved ->
                book.ForceRemoveEmbedding()
            | AuthorsUpdated (authors, dateTime) ->
                book.UpdateAuthors authors dateTime
            | EditorUpdated (editor, dateTime) ->
                book.UpdateEditor editor dateTime
            | YearUpdated (year, dateTime) ->
                book.UpdateYear year dateTime
            | IsbnUpdated (isbn, dateTime) ->
                book.UpdateIsbn isbn dateTime
            | SbnCodeUpdated sbnCode ->
                book.UpdateSbnCode sbnCode
            | SbnCodeUnset ->
                book.UnsetSbnCode()
            | AuthorAdded (authorId, dateTime) ->
                book.AddAuthor authorId dateTime
            | AuthorsAdded (additionalAuthors, dateTime) ->
                book.AddAuthors additionalAuthors dateTime
            | AuthorRemoved (authorId, dateTime) ->
                book.RemoveAuthor authorId dateTime
            | BookSealed dateTime ->
                book.Seal dateTime
            | BookUnsealed dateTime ->
                book.Unseal dateTime
            | TranslatorAdded (translatorId, dateTime) ->
                book.AddTranslator translatorId dateTime
            | TranslatorRemoved (translatorId, dateTime) ->
                book.RemoveTranslator translatorId dateTime
            | LanguageAdded (language, dateTime) ->
                book.AddLanguage language dateTime
            | LanguageRemoved (language, dateTime) ->
                book.RemoveLanguage language dateTime
            | CurrentLoanSet (loanId, dateTime) ->
                book.SetCurrentLoan loanId dateTime
            | CurrentLoanFromReservationSet (reservationId, loanId, dateTime) ->
                book.SetCurrentLoanFromReservation reservationId loanId dateTime
            | LoanReleased (loanId, dateTime) ->
                book.ReleaseLoan loanId dateTime
            | ReservationAdded _
            | ReservationRemoved _ ->
                Ok book
            | MainCategoryChanged (category, dateTime) ->
                book.ChangeMainCategory category dateTime
            | AdditionalCategoryAdded (category, dateTime) ->
                book.AddAdditionalCategory category dateTime
            | AdditionalCategoryRemoved (category, dateTime) ->
                book.RemoveAdditionalCategory category dateTime
            | AdditionalCategoriesReplaced (additionalCategories, dateTime) ->
                book.ReplaceAdditionalCategories additionalCategories dateTime
            
            | BulkUpdated (bulkBookEdit, dateTime) ->
                book.BulkUpdate bulkBookEdit dateTime

            | DistributionPointSet (distributionPoint, userId, dateTime) ->
                book.SetDistributionPoint distributionPoint userId dateTime
            | DistributionPointUnset (userId, dateTime) ->
                book.UnsetDistributionPoint userId dateTime

            | TagAdded (tag, dateTime) ->
                book.AddTag tag dateTime
            | TagRemoved (tag, dateTime) ->
                book.RemoveTag tag dateTime
            | TagsAdded (tags, dateTime) ->
                book.AddTags tags dateTime
            | TagsRemoved (tags, dateTime) ->
                book.RemoveTags tags dateTime
            | TagsCleared dateTime ->
                book.ClearTags dateTime
            | ImageUrlSet (imageUrl, dateTime) ->
                book.SetImageUrl imageUrl dateTime
            | ImageUrlRemoved dateTime ->
                book.RemoveImageUrl dateTime
            | AvailabilitySet (availability, dateTime) ->
                book.SetAvailability availability dateTime            
            | PaperAdded paper  -> 
                book.AddPaper paper
            | PapersAdded papers  ->
                book.AddPapers papers
            | PaperRemoved paperId  ->
                book.RemovePaper paperId
            | PaperDescriptionAndEmbeddingSet (paperId, description, embeddingId, _) ->
                book.SetPaperDescriptionAndEmbedding (paperId, description, embeddingId)
            |> Result.map BookAggregate

    static member Deserialize (x: string): Result<BookEvent, string> =
        try
            JsonSerializer.Deserialize<BookEvent> (x, jsonOptions) |> Ok
        with
            | ex -> Error ex.Message
    
    member this.Serialize =
        JsonSerializer.Serialize (this, jsonOptions)