namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons
open System.Text.Json

type TenantEvent =
    | NoOp
    | Deactivated
    | Activated
    | ScheduledForDeletion of DateTime
    | TagAdded of Tag
    | TagRemoved of Tag
    | TagReplaced of Tag * Tag
    | PatronAdded of UserId * PatronRole
    | PatronDemoted of UserId
    | PatronPromoted of UserId
    | PatronRemoved of UserId
    | PatronInvited of UserId * PatronInvitationCode
    | PatronSuspended of UserId * string
    | PatronReadmitted of UserId
    | InvitedPatronConvertedToPatron of PatronInvitationCode
    | PatronInvitationRevoked of UserId
    | PublicSet
    | PublicRequested
    | ReservationNotificationPreferenceSet of NotificationPreference
    | LoanNotificationPreferenceSet of NotificationPreference
    | PrivateSet
    | JoinPinGenerated2 of string
    | JoinRequestSubmitted2 of UserId
    | JoinRequestApproved2 of UserId
    | JoinRequestRejected2 of UserId
    | GeoLocSettingsDisabled
    | GeoLocSettingsSet of GeoLocSettings
    | GuestLoanProximityEnabled of meters: double
    | GuestLoanProximityDisabled
    | PartnerKeyAdded of PartnerApiKey
    | CatalogKeyRevoked of CatalogApiKey * DateTime
    | PartnerKeyRemoved of PartnerApiKey

    interface Event<TenantAggregate> with
        member this.Process(tenantAggregate: TenantAggregate) : Result<TenantAggregate, string> =
            let tenant = tenantAggregate.Value
            match this with
            | NoOp -> Ok tenant
            | Deactivated -> tenant.Deactivate
            | Activated -> tenant.Activate
            | ScheduledForDeletion date -> tenant.ScheduleForDeletion date
            | TagAdded tag -> tenant.AddTag tag
            | TagRemoved tag -> tenant.RemoveTag tag
            | TagReplaced(oldTag, newTag) -> tenant.ReplaceTag(oldTag, newTag)
            | PatronAdded(userId, role) -> tenant.AddPatron(userId, role)
            | PatronDemoted userId -> tenant.DemotePatron userId
            | PatronPromoted userId -> tenant.PromotePatron userId
            | PatronRemoved userId -> tenant.RemovePatron userId
            | PatronInvited(userId, invitationCode) -> tenant.InvitePatron(userId, invitationCode)
            | InvitedPatronConvertedToPatron invitationCode -> tenant.ConvertInvitedPatronToPatron invitationCode
            | PatronSuspended(userId, reason) -> tenant.SuspendPatron(userId, reason)
            | PatronReadmitted userId -> tenant.ReAdmittPatron userId
            | PublicSet -> tenant.SetPublic()
            | PublicRequested -> tenant.RequestPublic()
            | ReservationNotificationPreferenceSet n -> tenant.SetReservationNotificationPreference n
            | LoanNotificationPreferenceSet n -> tenant.SetLoanNotificaitonPreference n
            | PrivateSet -> tenant.SetPrivate()
            | PatronInvitationRevoked userId -> tenant.RevokeInvitation userId
            | JoinPinGenerated2 pin -> tenant.GenerateJoinPin2 pin
            | JoinRequestSubmitted2 userId -> tenant.AddJoinRequest2 userId
            | JoinRequestApproved2 userId -> tenant.ApproveJoinRequest2 userId
            | JoinRequestRejected2 userId -> tenant.RejectJoinRequest2 userId
            | GeoLocSettingsDisabled -> tenant.DisableGeoLocSettings()
            | GeoLocSettingsSet settings -> tenant.SetGeoLocSettings settings
            | GuestLoanProximityEnabled meters -> tenant.EnableGuestLoanProximity meters
            | GuestLoanProximityDisabled -> tenant.DisableGuestLoanProximity()
            | PartnerKeyAdded partnerApiKey -> tenant.AddPartnerKey partnerApiKey
            | CatalogKeyRevoked(catalogApiKey, now) -> tenant.RevokeCatalogKey(catalogApiKey, now)
            | PartnerKeyRemoved partnerApiKey -> tenant.RemovePartnerKey partnerApiKey
            |> Result.map TenantAggregate

    static member Deserialize(x: string) : Result<TenantEvent, string> =
        try
            JsonSerializer.Deserialize<TenantEvent>(x, jsonOptions) |> Ok
        with ex ->
            Error ex.Message

    member this.Serialize = JsonSerializer.Serialize(this, jsonOptions)
