namespace RoomToRentRadar.Domain.ValueObjects;

using RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Immutable search criteria stored inside a saved search.
/// Supports both US04 filter criteria (price, area, room type, keyword, amenities, radius)
/// and US05 map polygon area search.
/// </summary>
public sealed class SavedSearchCriteria : IEquatable<SavedSearchCriteria>
{
    public const int MaxKeywordLength = 120;
    public const int MaxRoomTypeLength = 64;
    public const int MaxAmenitiesCount = 20;
    public const int MaxAmenityLength = 64;
    public const double MaxRadiusKm = 100.0;

    public decimal? MinPrice { get; }
    public decimal? MaxPrice { get; }
    public double? MinArea { get; }
    public double? MaxArea { get; }
    public string? RoomType { get; }
    public string? Keyword { get; }
    public GeoLocation? CenterLocation { get; }
    public double? RadiusInKm { get; }
    public GeoPolygon? AreaPolygon { get; }
    public IReadOnlyList<string> Amenities { get; }

    private SavedSearchCriteria(
        decimal? minPrice,
        decimal? maxPrice,
        double? minArea,
        double? maxArea,
        string? roomType,
        string? keyword,
        GeoLocation? centerLocation,
        double? radiusInKm,
        GeoPolygon? areaPolygon,
        IReadOnlyList<string> amenities)
    {
        MinPrice = minPrice;
        MaxPrice = maxPrice;
        MinArea = minArea;
        MaxArea = maxArea;
        RoomType = roomType;
        Keyword = keyword;
        CenterLocation = centerLocation;
        RadiusInKm = radiusInKm;
        AreaPolygon = areaPolygon;
        Amenities = amenities;
    }

    public static SavedSearchCriteria Create(
        decimal? minPrice = null,
        decimal? maxPrice = null,
        double? minArea = null,
        double? maxArea = null,
        string? roomType = null,
        string? keyword = null,
        GeoLocation? centerLocation = null,
        double? radiusInKm = null,
        GeoPolygon? areaPolygon = null,
        IEnumerable<string>? amenities = null)
    {
        if (minPrice is < 0)
        {
            throw new InvalidSavedSearchException("MinPrice cannot be negative.");
        }

        if (maxPrice is < 0)
        {
            throw new InvalidSavedSearchException("MaxPrice cannot be negative.");
        }

        if (minPrice.HasValue && maxPrice.HasValue && minPrice.Value > maxPrice.Value)
        {
            throw new InvalidSavedSearchException("MinPrice cannot be greater than MaxPrice.");
        }

        if (minArea.HasValue && (!double.IsFinite(minArea.Value) || minArea.Value < 0))
        {
            throw new InvalidSavedSearchException("MinArea must be a finite non-negative number.");
        }

        if (maxArea.HasValue && (!double.IsFinite(maxArea.Value) || maxArea.Value < 0))
        {
            throw new InvalidSavedSearchException("MaxArea must be a finite non-negative number.");
        }

        if (minArea.HasValue && maxArea.HasValue && minArea.Value > maxArea.Value)
        {
            throw new InvalidSavedSearchException("MinArea cannot be greater than MaxArea.");
        }

        var normalizedRoomType = NormalizeOptionalText(roomType, MaxRoomTypeLength, nameof(roomType));
        var normalizedKeyword = NormalizeOptionalText(keyword, MaxKeywordLength, nameof(keyword));

        if (radiusInKm.HasValue)
        {
            if (!double.IsFinite(radiusInKm.Value) || radiusInKm.Value <= 0 || radiusInKm.Value > MaxRadiusKm)
            {
                throw new InvalidSavedSearchException($"RadiusInKm must be greater than 0 and at most {MaxRadiusKm} km.");
            }

            if (!centerLocation.HasValue)
            {
                throw new InvalidSavedSearchException("CenterLocation (latitude and longitude) is required when RadiusInKm is specified.");
            }
        }
        else if (centerLocation.HasValue)
        {
            throw new InvalidSavedSearchException("RadiusInKm is required when CenterLocation is specified.");
        }

        var normalizedAmenities = NormalizeAmenities(amenities);

        var hasAnyCriterion =
            minPrice.HasValue ||
            maxPrice.HasValue ||
            minArea.HasValue ||
            maxArea.HasValue ||
            normalizedRoomType is not null ||
            normalizedKeyword is not null ||
            radiusInKm.HasValue ||
            areaPolygon is not null ||
            normalizedAmenities.Count > 0;

        if (!hasAnyCriterion)
        {
            throw new InvalidSavedSearchException("A saved search must specify at least one filter criterion or a map polygon area.");
        }

        return new SavedSearchCriteria(
            minPrice,
            maxPrice,
            minArea,
            maxArea,
            normalizedRoomType,
            normalizedKeyword,
            centerLocation,
            radiusInKm,
            areaPolygon,
            normalizedAmenities);
    }

    private static string? NormalizeOptionalText(string? value, int maxLength, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new InvalidSavedSearchException($"{fieldName} must not exceed {maxLength} characters.");
        }

        return trimmed;
    }

    private static IReadOnlyList<string> NormalizeAmenities(IEnumerable<string>? amenities)
    {
        if (amenities is null)
        {
            return Array.AsReadOnly(Array.Empty<string>());
        }

        var distinct = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in amenities)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            if (trimmed.Length > MaxAmenityLength)
            {
                throw new InvalidSavedSearchException($"Each amenity must not exceed {MaxAmenityLength} characters.");
            }

            if (seen.Add(trimmed))
            {
                distinct.Add(trimmed);
            }
        }

        if (distinct.Count > MaxAmenitiesCount)
        {
            throw new InvalidSavedSearchException($"A saved search cannot filter by more than {MaxAmenitiesCount} amenities.");
        }

        return distinct.AsReadOnly();
    }

    public bool Equals(SavedSearchCriteria? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;

        return MinPrice == other.MinPrice
            && MaxPrice == other.MaxPrice
            && Nullable.Equals(MinArea, other.MinArea)
            && Nullable.Equals(MaxArea, other.MaxArea)
            && string.Equals(RoomType, other.RoomType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(Keyword, other.Keyword, StringComparison.OrdinalIgnoreCase)
            && Nullable.Equals(CenterLocation, other.CenterLocation)
            && Nullable.Equals(RadiusInKm, other.RadiusInKm)
            && Equals(AreaPolygon, other.AreaPolygon)
            && Amenities.Count == other.Amenities.Count
            && Amenities.All(a => other.Amenities.Contains(a, StringComparer.OrdinalIgnoreCase));
    }

    public override bool Equals(object? obj) => Equals(obj as SavedSearchCriteria);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(MinPrice);
        hash.Add(MaxPrice);
        hash.Add(MinArea);
        hash.Add(MaxArea);
        hash.Add(RoomType, StringComparer.OrdinalIgnoreCase);
        hash.Add(Keyword, StringComparer.OrdinalIgnoreCase);
        hash.Add(CenterLocation);
        hash.Add(RadiusInKm);
        hash.Add(AreaPolygon);
        foreach (var amenity in Amenities.OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
        {
            hash.Add(amenity, StringComparer.OrdinalIgnoreCase);
        }
        return hash.ToHashCode();
    }
}
