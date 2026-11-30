using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>Where to put the camera so that a whole route is seen between the directions panels (SCR-MAP-02).</summary>
public static class RouteCamera
{
    /// <summary>Height over width of a typical phone map, used until the map has reported its size.</summary>
    public const double DefaultAspect = 1.8;

    private const double MinimumWidthMeters = 200;
    private const double SideMargin = 1.3;

    // Share of the map height covered by the from/to bar with its chips.
    private const double TopShare = 0.24;

    /// <summary>Share of the map height under the bottom sheet and the route credit above it.</summary>
    public const double SheetShare = 0.34;

    /// <summary>The same for the taller sheet that also asks for precise location.</summary>
    public const double TallSheetShare = 0.46;

    private const double MetersPerDegreeLatitude = 110_574.0;

    /// <param name="points">At least one point.</param>
    /// <param name="aspect">Map height divided by map width.</param>
    /// <param name="bottomShare">Share of the map height the bottom sheet covers.</param>
    public static (GeoPoint Center, double WidthMeters) Fit(
        IReadOnlyList<GeoPoint> points, double aspect, double bottomShare = SheetShare)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0)
        {
            throw new ArgumentException("A route camera needs at least one point.", nameof(points));
        }

        var safeAspect = double.IsFinite(aspect) && aspect > 0 ? aspect : DefaultAspect;
        var south = points.Min(p => p.Latitude);
        var north = points.Max(p => p.Latitude);
        var west = points.Min(p => p.Longitude);
        var east = points.Max(p => p.Longitude);
        var middle = new GeoPoint((south + north) / 2.0, (west + east) / 2.0);
        var (widthMeters, _) = MapGeometry.OffsetMeters(new(middle.Latitude, west), new(middle.Latitude, east));
        var (_, heightMeters) = MapGeometry.OffsetMeters(new(south, middle.Longitude), new(north, middle.Longitude));

        var visibleShare = 1.0 - TopShare - bottomShare;
        var cameraWidth = Math.Max(
            MinimumWidthMeters,
            Math.Max(
                Math.Abs(widthMeters) * SideMargin,
                Math.Abs(heightMeters) * SideMargin / (safeAspect * visibleShare)));

        // The free band sits above the middle of the screen, so the camera looks a little south of the route.
        var bandCenterShare = TopShare + visibleShare / 2.0;
        var shiftMeters = (0.5 - bandCenterShare) * cameraWidth * safeAspect;
        return (new GeoPoint(middle.Latitude - shiftMeters / MetersPerDegreeLatitude, middle.Longitude), cameraWidth);
    }
}
