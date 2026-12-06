using System.Globalization;

namespace RoomToRentRadar.Helpers;

/// <summary>
/// Formats server-computed amenity distances for the app (US16 AC3):
/// metres below one kilometre, one-decimal kilometres above, always with "~"
/// because the value is a straight-line approximation.
/// </summary>
public static class AmenityDistanceFormatter
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    public static string Format(double distanceKm)
        => distanceKm < 1
            ? string.Create(
                Vietnamese,
                $"~{Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero):0} m")
            : string.Create(Vietnamese, $"~{distanceKm:0.0} km");
}
