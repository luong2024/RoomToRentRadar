using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Ports.Models.Amenities;

/// <summary>Stable use-case error codes mapped to ProblemDetails by the API.</summary>
public static class AmenitiesErrorCodes
{
    public const string ListingNotFound = "listing_not_found";
    public const string ListingMissingCoordinates = "listing_missing_coordinates";
    public const string InvalidLocation = "invalid_location";
    public const string InvalidCategory = "invalid_category";
}

public static class AmenitiesLimits
{
    /// <summary>Provider Nearby Search hard cap per request.</summary>
    public const int MaxResultsPerProviderRequest = 20;

    /// <summary>Guard against nonsensical configuration values.</summary>
    public const int MaxResultsPerGroupCeiling = 20;

    public const int MaxRadiusMeters = 50_000;
}

public sealed record AreaAmenitiesQuery(
    double Lat,
    double Lng,
    IReadOnlyList<AmenityCategory>? Categories);
