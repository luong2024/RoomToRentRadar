using Microsoft.Maui.Maps;
using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.Views.MapSearch;

internal readonly record struct MapViewportProjection(
    double Width,
    double Height,
    double CenterLongitude,
    double LongitudeSpan,
    double TopMercatorY,
    double MercatorSpanY)
{
    private const double MinimumSpan = 0.0000001;

    public static MapViewportProjection? Create(MapSpan? region, double width, double height)
    {
        if (region is null || width <= 0 || height <= 0 ||
            region.LatitudeDegrees <= MinimumSpan || region.LongitudeDegrees <= MinimumSpan)
            return null;

        double halfLatitudeSpan = region.LatitudeDegrees / 2.0;
        double top = MapBoundaryGeometry.LatitudeToMercatorY(region.Center.Latitude + halfLatitudeSpan);
        double bottom = MapBoundaryGeometry.LatitudeToMercatorY(region.Center.Latitude - halfLatitudeSpan);
        double span = top - bottom;
        if (Math.Abs(span) <= MinimumSpan)
            return null;

        return new MapViewportProjection(width, height, region.Center.Longitude, region.LongitudeDegrees, top, span);
    }

    public GeoCoordinate ToGeoCoordinate(PointF point)
    {
        double x = (point.X / Width) - 0.5;
        double y = point.Y / Height;
        double latitude = MapBoundaryGeometry.MercatorYToLatitude(TopMercatorY - y * MercatorSpanY);
        double longitude = CenterLongitude + x * LongitudeSpan;

        return new GeoCoordinate(
            Math.Clamp(latitude, -85.0511, 85.0511),
            Math.Clamp(longitude, -179.9999, 179.9999));
    }

    public PointF ToCanvasPoint(GeoCoordinate coordinate)
    {
        double x = (coordinate.Longitude - CenterLongitude) / LongitudeSpan;
        double mercatorY = MapBoundaryGeometry.LatitudeToMercatorY(coordinate.Latitude);
        double y = (TopMercatorY - mercatorY) / MercatorSpanY;

        return new PointF((float)((x + 0.5) * Width), (float)(y * Height));
    }
}
