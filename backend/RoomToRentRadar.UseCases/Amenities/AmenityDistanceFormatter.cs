using System.Globalization;

namespace RoomToRentRadar.UseCases.Amenities;

public static class AmenityDistanceFormatter
{
    /// <summary>
    /// Distances are approximate, so every value is prefixed with "~": metres below
    /// one kilometre, kilometres with one decimal from one kilometre up.
    /// </summary>
    public static string Format(double distanceKm)
    {
        var meters = (int)Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero);

        return meters < 1000
            ? string.Create(CultureInfo.InvariantCulture, $"~{meters} m")
            : string.Create(CultureInfo.InvariantCulture, $"~{meters / 1000d:F1} km");
    }
}
