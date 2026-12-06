using System.Collections.Generic;
using System.Globalization;

namespace RoomToRentRadar.Models;

public record ActiveFilterTag(string Key, string Label);

public record RoomReviewItem(
    string AuthorName,
    string AuthorRole,
    double Rating,
    bool IsPositive,
    string Comment,
    string CreatedAt)
{
    public string Icon => IsPositive ? "🌟" : "⚠️";
}

public class RoomFilterCriteria
{
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public double? MaxDistanceKm { get; set; }
    public double? MinAreaM2 { get; set; }
    public double? MinRating { get; set; }
    public string? RoomType { get; set; }
    public bool VerifiedOnly { get; set; }
    public bool UnverifiedOnly { get; set; }
    public List<string> SelectedAmenities { get; set; } = new();

    public bool HasAnyFilter =>
        MinPrice.HasValue ||
        MaxPrice.HasValue ||
        MaxDistanceKm.HasValue ||
        MinAreaM2.HasValue ||
        MinRating.HasValue ||
        !string.IsNullOrWhiteSpace(RoomType) ||
        VerifiedOnly ||
        UnverifiedOnly ||
        SelectedAmenities.Count > 0;

    public List<ActiveFilterTag> GetActiveTags()
    {
        var tags = new List<ActiveFilterTag>();

        if (MinPrice.HasValue || MaxPrice.HasValue)
        {
            var minText = MinPrice.HasValue ? $"{MinPrice.Value / 1_000_000m:0.#}tr" : "0";
            var maxText = MaxPrice.HasValue ? $"{MaxPrice.Value / 1_000_000m:0.#}tr" : "trở lên";
            tags.Add(new ActiveFilterTag("Price", $"Giá: {minText} - {maxText}"));
        }

        if (MaxDistanceKm.HasValue)
            tags.Add(new ActiveFilterTag("Distance", $"≤ {MaxDistanceKm.Value:0.#} km tới ICTU"));

        if (MinAreaM2.HasValue)
            tags.Add(new ActiveFilterTag("Area", $"≥ {MinAreaM2.Value:0} m²"));

        if (MinRating.HasValue)
            tags.Add(new ActiveFilterTag("Rating", $"⭐ Từ {MinRating.Value:0.#} sao"));

        if (!string.IsNullOrWhiteSpace(RoomType))
            tags.Add(new ActiveFilterTag("RoomType", RoomType));

        if (VerifiedOnly)
            tags.Add(new ActiveFilterTag("Verified", "✓ ICTU đã duyệt"));

        if (UnverifiedOnly)
            tags.Add(new ActiveFilterTag("Unverified", "⏳ Ngoài ICTU / Chưa duyệt"));

        foreach (var amenity in SelectedAmenities)
            tags.Add(new ActiveFilterTag($"Amenity:{amenity}", amenity));

        return tags;
    }

    public RoomFilterCriteria Clone() => new()
    {
        MinPrice = MinPrice,
        MaxPrice = MaxPrice,
        MaxDistanceKm = MaxDistanceKm,
        MinAreaM2 = MinAreaM2,
        MinRating = MinRating,
        RoomType = RoomType,
        VerifiedOnly = VerifiedOnly,
        UnverifiedOnly = UnverifiedOnly,
        SelectedAmenities = new List<string>(SelectedAmenities)
    };
}

public static class GeoDirectionsHelper
{
    public static string BuildDirectionsUrl(double lat, double lng, string travelMode = "driving")
    {
        var latStr = lat.ToString("0.######", CultureInfo.InvariantCulture);
        var lngStr = lng.ToString("0.######", CultureInfo.InvariantCulture);
        return $"https://www.google.com/maps/dir/?api=1&destination={latStr},{lngStr}&travelmode={travelMode}";
    }
}
