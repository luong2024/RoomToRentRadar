using System.Globalization;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Helpers;

public sealed record AmenityCluster(IReadOnlyList<MapAmenityMarkerItem> Members)
{
    public bool IsSingle => Members.Count == 1;

    public MapAmenityMarkerItem? First => Members.Count == 0 ? null : Members[0];

    public double Lat => Members.Average(marker => marker.Lat);

    public double Lng => Members.Average(marker => marker.Lng);

    public double NearestDistanceKm => Members.Min(marker => marker.DistanceKm);

    public string CountLabel => Members.Count.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Screen-space grid clustering for the map amenity markers (US16 AC9). A
/// MemoryLayer renders one feature per cluster, so zoomed-out views stay cheap
/// and the marker count never degrades pan/zoom gestures.
/// </summary>
public static class AmenityClusterer
{
    public const double DefaultCellSizePixels = 56d;

    public static IReadOnlyList<AmenityCluster> Cluster(
        IReadOnlyList<MapAmenityMarkerItem> markers,
        Func<MapAmenityMarkerItem, (double X, double Y)> toScreen,
        double cellSizePixels = DefaultCellSizePixels)
    {
        if (markers.Count == 0)
        {
            return [];
        }

        if (!double.IsFinite(cellSizePixels) || cellSizePixels <= 0)
        {
            cellSizePixels = DefaultCellSizePixels;
        }

        var buckets = new Dictionary<(long Column, long Row), List<MapAmenityMarkerItem>>();
        var order = new List<(long Column, long Row)>();

        foreach (var marker in markers)
        {
            var (x, y) = toScreen(marker);
            var key = (
                (long)Math.Floor(x / cellSizePixels),
                (long)Math.Floor(y / cellSizePixels));

            if (!buckets.TryGetValue(key, out var bucket))
            {
                bucket = [];
                buckets[key] = bucket;
                order.Add(key);
            }

            bucket.Add(marker);
        }

        return order
            .Select(key => new AmenityCluster(buckets[key]))
            .OrderBy(cluster => cluster.NearestDistanceKm)
            .ThenBy(cluster => cluster.First!.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
