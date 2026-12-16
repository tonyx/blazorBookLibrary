
namespace BookLibrary.Domain
open FsToolkit.ErrorHandling
open BookLibrary.Shared.Commons
open System

type Editor = {
    TenantId: TenantId
    EditorId: EditorId
    Name: Name
    Sealed: Sealed
} with 
    static member New (tenantId: TenantId) (name: Name) (dateTime: DateTime)= 
        {   
            TenantId = tenantId
            EditorId = EditorId.New(); 
            Name = name;
            Sealed = Sealed.New(dateTime)
        }
    static member NewWithoutDate (tenantId: TenantId) (name: Name) = 
        Editor.New tenantId name DateTime.UtcNow
    member this.UpdateName (name: Name) (dateTime: DateTime)= 
        result
            {
                do! 
                    this.Sealed.IsSealed(dateTime)
                    |> not
                    |> Result.requireTrue "Editor is sealed"
                return { this with Name = name }
            }
    member this.Seal (dateTime: DateTime) =
        result
            {
                do! 
                    this.Sealed.IsSealed(dateTime)
                    |> not
                    |> Result.requireTrue "Editor is sealed"
                return { this with Sealed = this.Sealed.Seal(dateTime) } 
            }
    member this.Unseal (dateTime: DateTime) =
        { 
            this 
                with 
                    Sealed = this.Sealed.Unseal(dateTime) 
        } 
        |> Ok
