using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Services;

/// <summary>Exact point-in-polygon check used after the bounding box prefilter (ADR-006, US05 AC1).</summary>
public static class PolygonContainment
{
    /// <summary>
    /// True when the point is inside the area or on its border. A coordinate that is not finite is
    /// never inside.
    /// </summary>
    public static bool Contains(GeoPolygon polygon, double latitude, double longitude)
    {
        ArgumentNullException.ThrowIfNull(polygon);

        if (!double.IsFinite(latitude) || !double.IsFinite(longitude))
        {
            return false;
        }

        var point = polygon.ToPlane(latitude, longitude);
        var vertices = polygon.PlanarVertices;
        var inside = false;

        for (int i = 0, previous = vertices.Count - 1; i < vertices.Count; previous = i++)
        {
            var start = vertices[previous];
            var end = vertices[i];

            if (GeoPolygon.DistanceToSegmentKm(point, start, end) <= GeoPolygon.ToleranceKm)
            {
                return true;
            }

            // Ray casting to the east. Each edge owns its lower end only, so a ray through a shared
            // vertex is counted once and horizontal edges are skipped.
            if (start.Y > point.Y != end.Y > point.Y &&
                point.X < start.X + (point.Y - start.Y) / (end.Y - start.Y) * (end.X - start.X))
            {
                inside = !inside;
            }
        }

        return inside;
    }
}
