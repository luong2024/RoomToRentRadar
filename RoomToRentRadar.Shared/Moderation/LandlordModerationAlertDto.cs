namespace RoomToRentRadar.Shared.Moderation;

/// <summary>
/// A moderation outcome the owner must acknowledge or act on for one of their
/// listings. Active until the listing is edited, republished or resolved again.
/// </summary>
public sealed record LandlordModerationAlertDto(
    Guid ListingId,
    string ListingTitle,
    ModerationResolutionAction Action,
    string? Note,
    DateTime ResolvedAt);
