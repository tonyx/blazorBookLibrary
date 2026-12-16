namespace BookLibrary.Domain

open System
open Sharpino.Core
open BookLibrary.Shared.Commons

type TenantCommand =
    | Deactivate
    | Activate
    | ScheduleForDeletion of DateTime
    | AddTag of Tag
    | RemoveTag of Tag
    | ReplaceTag of (Tag * Tag)
    | AddPatron of (UserId * PatronRole)
    | DemotePatron of UserId
    | PromotePatron of UserId
    | RemovePatron of UserId
    | InvitePatron of UserId * PatronInvitationCode
    | ConvertInvitedPatronToPatron of PatronInvitationCode
    | RevokePatronInvitation of UserId
    | SuspendPatron of UserId * string
    | ReadmittPatron of UserId
    | SetPublic
    | RequestPublic
    | SetPrivate
    | SetReservationNotificationPreference of NotificationPreference
    | SetLoanNotificationPreference of NotificationPreference
    | GenerateJoinPin2 of string
    | SubmitJoinRequest2 of UserId
    | ApproveJoinRequest2 of UserId
    | RejectJoinRequest2 of UserId
    | DisableGeoLocSettings
    | SetGeoLocSettings of GeoLocSettings
    | EnableGuestLoanProximity of meters: double
    | DisableGuestLoanProximity
    | AddPartnerKey of PartnerApiKey
    | RevokeCatalogKey of CatalogApiKey * DateTime
    | RemovePartnerKey of PartnerApiKey

    interface AggregateCommand<TenantAggregate, TenantEvent> with
        member this.Execute(tenantAggregate: TenantAggregate) =
            let tenant = tenantAggregate.Value
            match this with
            | Deactivate -> tenant.Deactivate |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.Deactivated ]))
            | Activate -> tenant.Activate |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.Activated ]))
            | ScheduleForDeletion date ->
                tenant.ScheduleForDeletion date
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.ScheduledForDeletion date ]))
            | AddTag tag -> tenant.AddTag tag |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.TagAdded tag ]))
            | RemoveTag tag ->
                tenant.RemoveTag tag
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.TagRemoved tag ]))
            | ReplaceTag(oldTag, newTag) ->
                tenant.ReplaceTag(oldTag, newTag)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.TagReplaced(oldTag, newTag) ]))
            | AddPatron(userId, role) ->
                tenant.AddPatron(userId, role)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronAdded(userId, role) ]))
            | DemotePatron userId ->
                tenant.DemotePatron userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronDemoted userId ]))
            | PromotePatron userId ->
                tenant.PromotePatron userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronPromoted userId ]))
            | RemovePatron userId ->
                tenant.RemovePatron userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronRemoved userId ]))
            | InvitePatron(userId, invitationCode) ->
                tenant.InvitePatron(userId, invitationCode)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronInvited(userId, invitationCode) ]))
            | ConvertInvitedPatronToPatron invitationCode ->
                tenant.ConvertInvitedPatronToPatron invitationCode
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.InvitedPatronConvertedToPatron invitationCode ]))
            | RevokePatronInvitation userId ->
                tenant.RevokeInvitation userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronInvitationRevoked userId ]))
            | SuspendPatron(userId, reason) ->
                tenant.SuspendPatron(userId, reason)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronSuspended(userId, reason) ]))
            | ReadmittPatron userId ->
                tenant.ReAdmittPatron(userId)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PatronReadmitted(userId) ]))
            | SetPublic -> tenant.SetPublic() |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PublicSet ]))
            | RequestPublic ->
                tenant.RequestPublic()
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PublicRequested ]))
            | SetPrivate -> tenant.SetPrivate() |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PrivateSet ]))
            | SetReservationNotificationPreference n ->
                tenant.SetReservationNotificationPreference n
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.ReservationNotificationPreferenceSet n ]))
            | SetLoanNotificationPreference n ->
                tenant.SetLoanNotificaitonPreference n
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.LoanNotificationPreferenceSet n ]))
            | GenerateJoinPin2 pin ->
                tenant.GenerateJoinPin2 pin
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.JoinPinGenerated2 pin ]))
            | SubmitJoinRequest2 userId ->
                tenant.AddJoinRequest2 userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.JoinRequestSubmitted2 userId ]))
            | ApproveJoinRequest2 userId ->
                tenant.ApproveJoinRequest2 userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.JoinRequestApproved2 userId ]))
            | RejectJoinRequest2 userId ->
                tenant.RejectJoinRequest2 userId
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.JoinRequestRejected2 userId ]))
            | DisableGeoLocSettings ->
                tenant.DisableGeoLocSettings()
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.GeoLocSettingsDisabled ]))
            | SetGeoLocSettings settings ->
                tenant.SetGeoLocSettings settings
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.GeoLocSettingsSet settings ]))
            | EnableGuestLoanProximity meters ->
                tenant.EnableGuestLoanProximity meters
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.GuestLoanProximityEnabled meters ]))
            | DisableGuestLoanProximity ->
                tenant.DisableGuestLoanProximity()
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.GuestLoanProximityDisabled ]))
            | AddPartnerKey partnerApiKey ->
                tenant.AddPartnerKey partnerApiKey
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PartnerKeyAdded partnerApiKey ]))
            | RevokeCatalogKey(catalogApiKey, now) ->
                tenant.RevokeCatalogKey(catalogApiKey, now)
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.CatalogKeyRevoked(catalogApiKey, now) ]))
            | RemovePartnerKey partnerApiKey ->
                tenant.RemovePartnerKey partnerApiKey
                |> Result.map (fun t -> (TenantAggregate t, [ TenantEvent.PartnerKeyRemoved partnerApiKey ]))

        member this.Undoer = None
