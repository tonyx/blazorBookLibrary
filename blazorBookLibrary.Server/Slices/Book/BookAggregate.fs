namespace BookLibrary.Domain

open System
open System.Globalization
open System.Text.Json
open FsToolkit.ErrorHandling
open Sharpino
open BookLibrary.Shared.Commons

type Book001 =
    { TenantId: TenantId
      BookId: BookId
      Title: Title
      ImageUrl: Option<Uri>
      Description: Option<string>
      OptionalEmbedding: Option<EmbeddingDataId>
      Availability: Availability
      DistributionPoint: Option<DistributionPointId>

      Authors: List<AuthorId>
      Translators: List<AuthorId>
      Languages: List<CultureInfo>
      CurrentLoan: Option<LoanId>
      Editor: Option<EditorId>
      MainCategory: Category
      AdditionalCategories: List<Category>
      Tags: List<Tag>
      Year: Year
      Isbn: Isbn
      Sealed: Sealed }

    with
        member this.Upcast(): Book =
            {
                TenantId = this.TenantId
                BookId = this.BookId
                Title = this.Title
                Papers = []
                ImageUrl = this.ImageUrl
                Description = this.Description
                OptionalEmbedding = this.OptionalEmbedding
                Availability = this.Availability
                DistributionPoint = this.DistributionPoint
                Authors = this.Authors
                Translators = this.Translators
                Languages = this.Languages
                CurrentLoan = this.CurrentLoan
                Editor = this.Editor
                MainCategory = this.MainCategory
                AdditionalCategories = this.AdditionalCategories
                Tags = this.Tags
                Year = this.Year
                Isbn = this.Isbn
                SbnCode = None
                Sealed = this.Sealed
            }

type BookAggregate =
    | BookAggregate of Book

    member this.Value = let (BookAggregate book) = this in book
    member this.Id = this.Value.BookId.Value
    static member StorageName = "_book"
    static member Version = "_01"
    member this.Serialize = (this.Value, jsonOptions) |> JsonSerializer.Serialize

    static member Deserialize(data: string) =
        try
            JsonSerializer.Deserialize<Book>(data, jsonOptions)
            |> BookAggregate
            |> Ok
        with ex ->
            try
                let book001 = JsonSerializer.Deserialize<Book001>(data, jsonOptions)
                Ok (BookAggregate (book001.Upcast()))
            with ex2 ->
                Error $"error deserializing {data}\n
                    ex1: {ex.Message}
                    ex2: {ex2.Message}"
