using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Client-side shapes for the map. Accurate enough at the sizes an area search allows.</summary>
public static class MapGeometry
{
    private const double MetersPerDegreeLatitude = 110_574.0;
    private const double MetersPerDegreeLongitudeAtEquator = 111_320.0;
    private const int CirclePoints = GeoPolygon.MaxVertices;

    // "Search this area" appears after the centre moves a quarter of the screen or the zoom changes by a fifth.
    private const double MoveShare = 0.25;
    private const double ZoomShare = 0.2;

    /// <summary>BR-SRCH-09.</summary>
    public static readonly IReadOnlyList<int> RadiusOptionsMeters = [300, 500, 1000, 2000, 3000];

    public static double DistanceMeters(GeoPoint a, GeoPoint b)
    {
        var (east, north) = OffsetMeters(a, b);
        return double.Hypot(east, north);
    }

    /// <summary>How far apart two points are along each direction, both as positive distances.</summary>
    public static (double East, double North) OffsetMeters(GeoPoint a, GeoPoint b)
    {
        var meanLatitude = (a.Latitude + b.Latitude) / 2.0;
        return (
            Math.Abs(b.Longitude - a.Longitude) * MetersPerDegreeLongitude(meanLatitude),
            Math.Abs(b.Latitude - a.Latitude) * MetersPerDegreeLatitude);
    }

    /// <summary>BR-SRCH-09: a circle as a 20-point polygon, the most BR-SRCH-07 allows.</summary>
    public static IReadOnlyList<GeoPoint> CircleAround(GeoPoint center, double radiusMeters) =>
        Enumerable.Range(0, CirclePoints)
            .Select(i => 2.0 * Math.PI * i / CirclePoints)
            .Select(angle => new GeoPoint(
                center.Latitude + radiusMeters * Math.Sin(angle) / MetersPerDegreeLatitude,
                center.Longitude + radiusMeters * Math.Cos(angle) / MetersPerDegreeLongitude(center.Latitude)))
            .ToArray();

    /// <summary>
    /// BR-SRCH-10: the corners of the visible rectangle, or <c>null</c> when it cannot be searched
    /// (larger than 100 km², or not yet laid out).
    /// </summary>
    public static IReadOnlyList<GeoPoint>? ViewportArea(MapViewport viewport)
    {
        var (south, west) = (viewport.SouthWest.Latitude, viewport.SouthWest.Longitude);
        var (north, east) = (viewport.NorthEast.Latitude, viewport.NorthEast.Longitude);
        GeoPoint[] corners = [new(south, west), new(south, east), new(north, east), new(north, west)];

        return GeoPolygon.FindIssue(corners) is null ? corners : null;
    }

    public static bool HasMovedFrom(MapViewport searched, MapViewport current)
    {
        var width = searched.NorthEast.Longitude - searched.SouthWest.Longitude;
        var height = searched.NorthEast.Latitude - searched.SouthWest.Latitude;
        var currentWidth = current.NorthEast.Longitude - current.SouthWest.Longitude;

        return Math.Abs(current.Center.Longitude - searched.Center.Longitude) > MoveShare * width ||
               Math.Abs(current.Center.Latitude - searched.Center.Latitude) > MoveShare * height ||
               Math.Abs(currentWidth - width) > ZoomShare * width;
    }

    /// <summary>Ground width of the screen; correct even when it spans more than half the world.</summary>
    public static double WidthMeters(MapViewport screen) =>
        (screen.NorthEast.Longitude - screen.SouthWest.Longitude) *
        MetersPerDegreeLongitude(screen.Center.Latitude);

    private static double MetersPerDegreeLongitude(double latitude) =>
        MetersPerDegreeLongitudeAtEquator * Math.Cos(latitude * Math.PI / 180.0);
}
