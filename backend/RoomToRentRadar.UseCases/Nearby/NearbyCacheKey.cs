using System.Globalization;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.UseCases.Nearby;

/// <summary>
/// Cache key for a cell + radius + category set. Category order is normalised and the
/// codes are wire values, so the key is stable across processes and restarts.
/// </summary>
public static class NearbyCacheKey
{
    public static string Build(string geohash, double radiusKm, IReadOnlyList<AmenityCategory> categories)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"nearby:{geohash}:{radiusKm:0.###}:{string.Join('+', categories.OrderBy(category => category).Select(AmenityCategoryWire.ToWireValue))}");
}
