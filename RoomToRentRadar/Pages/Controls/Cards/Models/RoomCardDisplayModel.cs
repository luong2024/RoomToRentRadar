using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Pages.Controls.Cards.Models;

/// <summary>
/// What a room card shows (SCR-HOME-01, US01 AC2). The text properties are formatted for the current
/// language when read, so a list must be rebuilt after a language switch (US15).
/// </summary>
public sealed record RoomCardDisplayModel
{
    public string Id { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public decimal PricePerMonth { get; init; }
    public double AreaSquareMeters { get; init; }
    public string Address { get; init; } = string.Empty;
    public double DistanceMeters { get; init; }
    public string ThumbnailUrl { get; init; } = string.Empty;
    public bool IsVerified { get; init; } = true;
    public bool IsAvailable { get; init; } = true;
    public bool IsBookmarked { get; init; }
    public bool IsInCompare { get; init; }
    public IReadOnlyList<string> Amenities { get; init; } = [];
    public RoomType? RoomType { get; init; }
    public Furnishing? Furnishing { get; init; }
    public double? AverageRating { get; init; }
    public int TotalReviews { get; init; }

    /// <summary>Short name of the campus <see cref="DistanceMeters"/> is measured from (BR-SRCH-03).</summary>
    public string CampusName { get; init; } = "ICTU";

    /// <summary>
    /// Language the card was built for. It makes a rebuilt card unequal to the previous one, so bound
    /// views re-read the formatted texts.
    /// </summary>
    public string Language { get; init; } = string.Empty;

    public string DistanceFormatted => DistanceMeters < 1000
        ? $"{DistanceMeters:F0}m from campus"
        : $"{(DistanceMeters / 1000.0):F1}km from campus";

    public string AreaFormatted => $"{AreaSquareMeters.ToString("0.#", Culture)} m²";

    public bool HasRoomType => RoomType.HasValue;

    public string RoomTypeText => RoomType is { } roomType
        ? AppResources.GetString($"RoomType_{roomType}")
        : string.Empty;

    public bool HasFurnishing => Furnishing.HasValue;

    public string FurnishingText => Furnishing is { } furnishing
        ? AppResources.GetString($"Card_Furnishing_{furnishing}")
        : string.Empty;

    public string EstimatedMotorbikeText
    {
        get
        {
            const double motorbikeMinutesPerKm = 3.0;
            var minutes = Math.Max(1, (int)Math.Round((DistanceMeters / 1000.0) * motorbikeMinutesPerKm, MidpointRounding.AwayFromZero));
            return string.Format(Culture, AppResources.GetString("Card_MotorbikeMinutesFormat"), minutes);
        }
    }

    /// <summary>"2.5M/mo" / "2,5 tr/tháng", in the same form as the room detail (ui-ux-spec §6).</summary>
    public string PriceText => CultureFormatting.FormatMonthlyPrice((long)PricePerMonth, Culture);

    /// <summary>"25 m² · Boarding room · Furnished"; unknown parts are left out.</summary>
    public string MetaText
    {
        get
        {
            var parts = new List<string> { $"{AreaSquareMeters.ToString("0.#", Culture)} m²" };
            if (RoomType is { } roomType)
            {
                parts.Add(AppResources.GetString($"RoomType_{roomType}"));
            }

            if (Furnishing is { } furnishing)
            {
                parts.Add(AppResources.GetString($"Card_Furnishing_{furnishing}"));
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>"1.2 km to ICTU"; every distance names its campus (docs/ui-ux-spec.md §2.3).</summary>
    public string DistanceText => string.Format(
        Culture,
        AppResources.GetString("Card_Distance"),
        DistanceInKilometres,
        CampusName);

    /// <summary>
    /// The straight-line distance is only precise to 0.1 km (BR-SRCH-03), so it is always shown in
    /// kilometres, and a value that would read "0.0" shows "&lt; 0.1" (docs/ui-ux-spec.md §6).
    /// </summary>
    private string DistanceInKilometres => DistanceMeters < 50
        ? $"< {0.1.ToString("0.0", Culture)}"
        : (DistanceMeters / 1000.0).ToString("0.0", Culture);

    /// <summary>Cover photo address; <c>null</c> shows the placeholder only (BR-MED-05).</summary>
    public Uri? ThumbnailUri =>
        Uri.TryCreate(ThumbnailUrl, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            ? uri
            : null;

    public string VerifiedText => AppResources.GetString("Card_Verified");

    public string CompareText => AppResources.GetString(IsInCompare ? "Card_InCompare" : "Card_Compare");

    public string CompareDescription => Format(
        IsInCompare ? "Card_RemoveCompareDescription" : "Card_CompareDescription",
        Title);

    public string SaveDescription => Format("Card_SaveDescription", Title);

    public bool HasRating => TotalReviews > 0 && AverageRating is { } avg && double.IsFinite(avg) && avg > 0;

    public string RatingBadgeText => HasRating
        ? $"{AverageRating!.Value.ToString("0.0", Culture)} ({TotalReviews.ToString(Culture)})"
        : string.Empty;

    public string RatingAccessibilityText => HasRating
        ? string.Format(Culture, AppResources.GetString("Card_RatingAccessibility"), AverageRating!.Value.ToString("0.0", Culture), TotalReviews)
        : string.Empty;

    /// <summary>One screen-reader sentence for the whole card.</summary>
    public string AccessibilityText => string.Join(
        ", ",
        new[]
        {
            Title,
            PriceText,
            MetaText,
            DistanceText,
            HasRating ? RatingAccessibilityText : null,
            IsVerified ? VerifiedText : null
        }.Where(part => !string.IsNullOrEmpty(part)));

    private static CultureInfo Culture => AppResources.Culture ?? CultureInfo.CurrentCulture;

    private static string Format(string key, string value) =>
        string.Format(Culture, AppResources.GetString(key), value);
}
