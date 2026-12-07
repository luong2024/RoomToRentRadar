using Fonts;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Pages.Controls.RoomDetail.Models;

/// <summary>
/// Display model for a single key fact card (Area, Room type, Occupants, Furnishing, Availability, Distance).
/// </summary>
public sealed record KeyFactItem(string IconGlyph, string Label, string Value);

/// <summary>
/// Display row model grouping up to three key fact cards into a fixed 3-column grid row.
/// </summary>
public sealed record KeyFactRowItem(KeyFactItem First, KeyFactItem? Second, KeyFactItem? Third)
{
    public bool HasSecond => Second is not null;
    public bool HasThird => Third is not null;
}

/// <summary>
/// Display model for a line item in the monthly utility costs breakdown.
/// </summary>
public sealed record CostRowItem(string Label, string ValueFormatted, bool IsHighlighted = false);

/// <summary>
/// Display model for an amenity badge or grid item.
/// </summary>
public sealed record AmenityDisplayItem(Amenity Amenity, string Name, string IconGlyph);

/// <summary>
/// Display row model pairing two amenities into a 2-column grid row to guarantee stable layout without wrapping bugs.
/// </summary>
public sealed record AmenityRowItem(AmenityDisplayItem Left, AmenityDisplayItem? Right)
{
    public bool HasRight => Right is not null;
}

/// <summary>
/// Display model for a safety verification item (CCTV, fire extinguisher, secure entrance, etc.).
/// </summary>
public sealed record SafetyCheckItem(SafetyFeature Feature, string Description, bool IsVerified, string IconGlyph);

/// <summary>
/// Display model for a house rule entry (quiet hours, curfew, guests, cooking, parking).
/// </summary>
public sealed record HouseRuleItem(string IconGlyph, string Title, string Detail);

/// <summary>
/// Display model for a commute mode estimate (motorbike, bus, walking).
/// </summary>
public sealed record CommuteModeItem(
    TravelMode Mode,
    string IconGlyph,
    string TimeFormatted,
    string DistanceFormatted,
    string Label);

/// <summary>
/// Lightweight card model for similar rooms shown when target listing is unavailable.
/// </summary>
public sealed record SimilarRoomDisplayModel(
    string Id,
    string Title,
    string PriceFormatted,
    string DistanceFormatted,
    string? ThumbnailUrl)
{
    public bool HasThumbnail => !string.IsNullOrWhiteSpace(ThumbnailUrl);
    public bool HasNoThumbnail => !HasThumbnail;
}

/// <summary>
/// Display model for the pre-contact house rules confirmation sheet (SCR-ROOM-01, US11 AC2, BR-HR-03).
/// </summary>
public sealed record HouseRulesSheetModel(
    string Title,
    string? QuietHoursValue,
    string? CurfewValue,
    string GuestsValue,
    string CookingValue)
{
    public bool HasQuietHours => !string.IsNullOrWhiteSpace(QuietHoursValue);
    public bool HasCurfew => !string.IsNullOrWhiteSpace(CurfewValue);
}
