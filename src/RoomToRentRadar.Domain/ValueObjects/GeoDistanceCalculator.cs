namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>Pure distance arithmetic. Callers retain their own validation and rounding policies.</summary>
public static class GeoDistanceCalculator
{
    private const double EarthRadiusKm = 6371.0;

    public static double ExactDistanceKm(double latitude1, double longitude1, double latitude2, double longitude2)
    {
        var dLat = DegreesToRadians(latitude2 - latitude1);
        var dLon = DegreesToRadians(longitude2 - longitude1);

        var lat1 = DegreesToRadians(latitude1);
        var lat2 = DegreesToRadians(latitude2);

        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2) * Math.Cos(lat1) * Math.Cos(lat2);

        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));

        return EarthRadiusKm * c;
    }

    public static double? RoundedDistanceKm(double? latitude1, double? longitude1, double? latitude2, double? longitude2)
    {
        if (!latitude1.HasValue || !longitude1.HasValue || !latitude2.HasValue || !longitude2.HasValue)
        {
            return null;
        }

        return Math.Round(ExactDistanceKm(latitude1.Value, longitude1.Value, latitude2.Value, longitude2.Value), 2);
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
}
