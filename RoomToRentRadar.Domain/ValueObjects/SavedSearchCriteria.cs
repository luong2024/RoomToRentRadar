using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// Immutable search criteria stored on a <see cref="SavedSearch"/> (BR-SRCH-01..08, BR-ALR-02).
/// Precomputes the polygon bounding box for fast matching.
/// </summary>
public sealed class SavedSearchCriteria
{
    public const double MinDistanceKm = 0.1;
    public const double MaxDistanceKmAllowed = 50.0;

    public static IReadOnlyList<string> AllowedSorts { get; } = new[] { "distance", "price_asc", "price_desc", "newest" };
    public static IReadOnlyList<string> AreaAllowedSorts { get; } = new[] { "distance", "price_asc", "price_desc" };

    public string CampusId { get; }
    public long? MinRentVnd { get; }
    public long? MaxRentVnd { get; }
    public double? MinAreaM2 { get; }
    public double? MaxAreaM2 { get; }
    public IReadOnlyList<RoomType> RoomTypes { get; }
    public double? MaxDistanceKm { get; }
    public string SortBy { get; }
    public GeoPolygon? Polygon { get; }
    public double? BboxMinLat { get; }
    public double? BboxMaxLat { get; }
    public double? BboxMinLng { get; }
    public double? BboxMaxLng { get; }

    public SavedSearchCriteria(
        string campusId,
        long? minRentVnd,
        long? maxRentVnd,
        double? minAreaM2,
        double? maxAreaM2,
        IReadOnlyList<RoomType>? roomTypes,
        double? maxDistanceKm,
        string? sortBy,
        GeoPolygon? polygon)
    {
        if (string.IsNullOrWhiteSpace(campusId))
        {
            throw new DomainValidationException("CampusId is required.", "VALIDATION_FAILED");
        }

        ValidateRentRange(minRentVnd, maxRentVnd);
        ValidateAreaRange(minAreaM2, maxAreaM2);
        ValidateDistance(maxDistanceKm);

        var normalizedRoomTypes = NormalizeRoomTypes(roomTypes);
        var normalizedSort = NormalizeSort(sortBy, polygon is not null);

        CampusId = campusId.Trim();
        MinRentVnd = minRentVnd;
        MaxRentVnd = maxRentVnd;
        MinAreaM2 = minAreaM2;
        MaxAreaM2 = maxAreaM2;
        RoomTypes = normalizedRoomTypes;
        MaxDistanceKm = maxDistanceKm;
        SortBy = normalizedSort;
        Polygon = polygon;
        BboxMinLat = polygon?.MinLatitude;
        BboxMaxLat = polygon?.MaxLatitude;
        BboxMinLng = polygon?.MinLongitude;
        BboxMaxLng = polygon?.MaxLongitude;
    }

    /// <summary>
    /// Evaluates whether a newly published listing satisfies every criterion (BR-ALR-02, BR-SRCH-01, -03, -07).
    /// </summary>
    public bool Matches(Room room, Campus campus)
    {
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(campus);

        if (!string.Equals(campus.Id, CampusId, StringComparison.Ordinal))
        {
            return false;
        }

        // BR-ALR-02: only listings that are currently Available and have been published (first approval) qualify.
        if (room.Status != ListingStatus.Available || !room.PublishedAtUtc.HasValue)
        {
            return false;
        }

        if (MinRentVnd.HasValue && room.MonthlyRentVnd < MinRentVnd.Value)
        {
            return false;
        }

        if (MaxRentVnd.HasValue && room.MonthlyRentVnd > MaxRentVnd.Value)
        {
            return false;
        }

        if (MinAreaM2.HasValue && room.AreaM2 < MinAreaM2.Value)
        {
            return false;
        }

        if (MaxAreaM2.HasValue && room.AreaM2 > MaxAreaM2.Value)
        {
            return false;
        }

        if (RoomTypes.Count > 0 && !RoomTypes.Contains(room.RoomType))
        {
            return false;
        }

        if (MaxDistanceKm.HasValue)
        {
            var distanceKm = HaversineDistanceCalculator.CalculateDistanceKm(
                campus.Latitude,
                campus.Longitude,
                room.Latitude,
                room.Longitude);
            if (!double.IsFinite(distanceKm) || distanceKm > MaxDistanceKm.Value)
            {
                return false;
            }
        }

        if (Polygon is not null)
        {
            if (room.Latitude < BboxMinLat!.Value || room.Latitude > BboxMaxLat!.Value ||
                room.Longitude < BboxMinLng!.Value || room.Longitude > BboxMaxLng!.Value)
            {
                return false;
            }

            if (!PolygonContainment.Contains(Polygon, room.Latitude, room.Longitude))
            {
                return false;
            }
        }

        return true;
    }

    private static void ValidateRentRange(long? minRentVnd, long? maxRentVnd)
    {
        if (minRentVnd is < 0 || maxRentVnd is < 0)
        {
            throw new DomainValidationException("Rent filters cannot be negative.", "INVALID_PRICE_RANGE");
        }

        if (minRentVnd.HasValue && maxRentVnd.HasValue && minRentVnd.Value > maxRentVnd.Value)
        {
            throw new DomainValidationException("MinRentVnd cannot be greater than MaxRentVnd.", "INVALID_PRICE_RANGE");
        }
    }

    private static void ValidateAreaRange(double? minAreaM2, double? maxAreaM2)
    {
        if ((minAreaM2.HasValue && (!double.IsFinite(minAreaM2.Value) || minAreaM2.Value < 0)) ||
            (maxAreaM2.HasValue && (!double.IsFinite(maxAreaM2.Value) || maxAreaM2.Value < 0)))
        {
            throw new DomainValidationException(
                "Area filters must be finite numbers greater than or equal to 0.", "INVALID_AREA_RANGE");
        }

        if (minAreaM2.HasValue && maxAreaM2.HasValue && minAreaM2.Value > maxAreaM2.Value)
        {
            throw new DomainValidationException("MinAreaM2 cannot be greater than MaxAreaM2.", "INVALID_AREA_RANGE");
        }
    }

    private static void ValidateDistance(double? maxDistanceKm)
    {
        if (!maxDistanceKm.HasValue)
        {
            return;
        }

        var d = maxDistanceKm.Value;
        if (!double.IsFinite(d) || d < MinDistanceKm || d > MaxDistanceKmAllowed)
        {
            throw new DomainValidationException(
                $"MaxDistanceKm must be between {MinDistanceKm} and {MaxDistanceKmAllowed} km.",
                "INVALID_DISTANCE_RANGE");
        }
    }

    private static IReadOnlyList<RoomType> NormalizeRoomTypes(IReadOnlyList<RoomType>? roomTypes)
    {
        if (roomTypes is null || roomTypes.Count == 0)
        {
            return Array.Empty<RoomType>();
        }

        foreach (var roomType in roomTypes)
        {
            if (!Enum.IsDefined(roomType))
            {
                throw new DomainValidationException("Unsupported room type.", "VALIDATION_FAILED");
            }
        }

        return Array.AsReadOnly(roomTypes.Distinct().ToArray());
    }

    private static string NormalizeSort(string? sortBy, bool hasPolygon)
    {
        var normalized = string.IsNullOrWhiteSpace(sortBy) ? "distance" : sortBy.Trim();
        var allowed = hasPolygon ? AreaAllowedSorts : AllowedSorts;
        if (!allowed.Contains(normalized, StringComparer.Ordinal))
        {
            throw new DomainValidationException($"Unsupported sort option '{normalized}'.", "INVALID_SORT_OPTION");
        }

        return normalized;
    }
}
