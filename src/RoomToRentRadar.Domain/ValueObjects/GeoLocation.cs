namespace RoomToRentRadar.Domain.ValueObjects;

using RoomToRentRadar.Domain.Exceptions;

/// <summary>
/// Immutable value object representing a geographic point with latitude and longitude.
/// </summary>
public readonly record struct GeoLocation
{
    public double Latitude { get; }
    public double Longitude { get; }

    public GeoLocation(double latitude, double longitude)
    {
        if (!IsValid(latitude, longitude))
        {
            throw new InvalidLocationException(latitude, longitude);
        }

        Latitude = latitude;
        Longitude = longitude;
    }

    public static GeoLocation? FromOptional(double? latitude, double? longitude)
    {
        if (latitude is null && longitude is null)
        {
            return null;
        }

        if (latitude is not double lat || longitude is not double lon)
        {
            throw new InvalidLocationException();
        }

        return new GeoLocation(lat, lon);
    }

    internal static bool IsValid(double latitude, double longitude) =>
        double.IsFinite(latitude) && latitude is >= -90 and <= 90 &&
        double.IsFinite(longitude) && longitude is >= -180 and <= 180;

    /// <summary>
    /// Calculates distance in kilometers to another location using the Haversine formula,
    /// rounded to 2 decimal places for user-facing display.
    /// </summary>
    public double DistanceToKm(GeoLocation other)
    {
        return Math.Round(ExactDistanceToKm(other), 2);
    }

    /// <summary>
    /// Calculates high-precision unrounded distance in kilometers to another location
    /// to avoid premature rounding collisions during distance comparison and sorting.
    /// </summary>
    public double ExactDistanceToKm(GeoLocation other) =>
        GeoDistanceCalculator.ExactDistanceKm(Latitude, Longitude, other.Latitude, other.Longitude);
}
