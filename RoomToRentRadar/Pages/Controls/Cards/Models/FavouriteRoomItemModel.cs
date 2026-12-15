using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Pages.Controls.Cards.Models;

/// <summary>
/// Display model for a saved room on SCR-FAV-01 (US06 AC3, BR-FAV-04).
/// Wraps <see cref="RoomCardDisplayModel"/> with current availability state and localization.
/// </summary>
public sealed record FavouriteRoomItemModel
{
    public RoomCardDisplayModel Card { get; init; } = new();

    public ListingStatus Status { get; init; } = ListingStatus.Available;

    public DateTime SavedAtUtc { get; init; }

    public bool IsAvailable => Status == ListingStatus.Available;

    public bool IsUnavailable => !IsAvailable;

    public double CardOpacity => IsAvailable ? 1.0 : 0.6;

    public string AvailabilityBadgeText
    {
        get
        {
            if (IsAvailable)
            {
                return string.Empty;
            }

            var key = Status switch
            {
                ListingStatus.Rented => "Fav_Status_Rented",
                ListingStatus.Unpublished => "Fav_Status_Unpublished",
                _ => "Fav_Status_Unavailable"
            };

            return AppResources.GetString(key);
        }
    }

    public string AccessibilityText => IsUnavailable && !string.IsNullOrWhiteSpace(AvailabilityBadgeText)
        ? $"{AvailabilityBadgeText}. {Card.AccessibilityText}"
        : Card.AccessibilityText;

    public string RemoveDescription => string.Format(
        AppResources.Culture ?? CultureInfo.CurrentCulture,
        AppResources.GetString("Fav_RemoveDescription"),
        Card.Title);
}
