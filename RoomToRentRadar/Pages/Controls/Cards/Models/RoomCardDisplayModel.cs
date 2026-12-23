using System.Globalization;
using RoomToRentRadar.Converters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Pages.Controls.Cards.Models;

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

    public string CampusName { get; init; } = "ICTU";

    public string Language { get; init; } = string.Empty;

    public string DistanceFormatted => DistanceMeters < 1000
        ? $"{DistanceMeters:F0}m from campus"
        : $"{(DistanceMeters / 1000.0):F1}km from campus";

    public string AreaFormatted => $"{AreaSquareMeters.ToString("0.#", AppCulture.Current)} m²";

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
            return string.Format(AppCulture.Current, AppResources.GetString("Card_MotorbikeMinutesFormat"), minutes);
        }
    }

    public string PriceText => CultureFormatting.FormatMonthlyPrice((long)PricePerMonth, AppCulture.Current);

    public string MetaText
    {
        get
        {
            var parts = new List<string> { $"{AreaSquareMeters.ToString("0.#", AppCulture.Current)} m²" };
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

    public string DistanceText => string.Format(
        AppCulture.Current,
        AppResources.GetString("Card_Distance"),
        DistanceInKilometres,
        CampusName);

    private string DistanceInKilometres => DistanceMeters < 50
        ? $"< {0.1.ToString("0.0", AppCulture.Current)}"
        : (DistanceMeters / 1000.0).ToString("0.0", AppCulture.Current);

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
        ? $"{AverageRating!.Value.ToString("0.0", AppCulture.Current)} ({TotalReviews.ToString(AppCulture.Current)})"
        : string.Empty;

    public string RatingAccessibilityText => HasRating
        ? string.Format(AppCulture.Current, AppResources.GetString("Card_RatingAccessibility"), AverageRating!.Value.ToString("0.0", AppCulture.Current), TotalReviews)
        : string.Empty;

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

    private static string Format(string key, string value) =>
        string.Format(AppCulture.Current, AppResources.GetString(key), value);
}
