using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>A WGS84 coordinate that is always finite and within range.</summary>
public sealed record GeoPoint
{
    public double Latitude { get; }

    public double Longitude { get; }

    public GeoPoint(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude is < -90.0 or > 90.0)
        {
            throw new DomainValidationException("Latitude must be between -90 and 90.");
        }

        if (!double.IsFinite(longitude) || longitude is < -180.0 or > 180.0)
        {
            throw new DomainValidationException("Longitude must be between -180 and 180.");
        }

        Latitude = latitude;
        Longitude = longitude;
    }
}
