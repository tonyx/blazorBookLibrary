
namespace BookLibrary.Domain
open BookLibrary.Shared.Commons
open System

type Review =
    {
        TenantId: TenantId
        ReviewId: ReviewId
        BookId: BookId
        UserId: UserId
        Comment: string
        Date: DateTime
        Hidden: bool
        Edited: bool
        ApprovalStatus: ApprovalStatus
    } with 
        static member New (tenantId: TenantId) (bookId: BookId) (userId: UserId) (comment: string) (dateTime: DateTime) = 
            {   
                TenantId = tenantId
                ReviewId = ReviewId.New();
                BookId = bookId;
                UserId = userId;
                Comment = comment;
                Date = dateTime;
                Hidden = false;
                Edited = false;
                ApprovalStatus = ApprovalStatus.Pending
            }
        static member NewHidden (tenantId: TenantId) (bookId: BookId) (userId: UserId) (comment: string) (dateTime: DateTime) = 
            {   
                TenantId = tenantId
                ReviewId = ReviewId.New();
                BookId = bookId;
                UserId = userId;
                Comment = comment;
                Date = dateTime;
                Hidden = true;
                Edited = false;
                ApprovalStatus = ApprovalStatus.Pending
            }

        member this.Edit (comment: string) = 
            { this with Comment = comment; Edited = true; ApprovalStatus = ApprovalStatus.Pending } |> Ok

        member this.Hide () = 
            { this with Hidden = true } |> Ok

        member this.Show () = 
            { this with Hidden = false } |> Ok

        member this.Approve (dateTime: DateTime) = 
            { this with ApprovalStatus = ApprovalStatus.Approved dateTime } |> Ok

        member this.Reject (dateTime: DateTime) = 
            { this with ApprovalStatus = ApprovalStatus.Rejected dateTime } |> Ok

