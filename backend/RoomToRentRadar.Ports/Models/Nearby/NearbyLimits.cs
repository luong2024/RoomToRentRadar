using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Ports.Models.Nearby;

public static class NearbyLimits
{
    public const int MaxPerGroup = 10;
    public const double MinRadiusKm = 0.5;
    public const double MaxRadiusKm = 5;

    public static double DefaultRadiusKm(AmenityCategory category) => category switch
    {
        AmenityCategory.Education or AmenityCategory.Health => 3d,
        AmenityCategory.Administration => 2d,
        AmenityCategory.Transport => 1.5d,
        AmenityCategory.Shopping or AmenityCategory.FoodLeisure => 1d,
        _ => 1d
    };

    public static bool IsValidCoordinate(double latitude, double longitude)
        => latitude is >= -90d and <= 90d
           && longitude is >= -180d and <= 180d
           && !(latitude == 0d && longitude == 0d);

    public static bool IsValidAreaRadius(double radiusKm)
        => radiusKm is >= MinRadiusKm and <= MaxRadiusKm;
}
