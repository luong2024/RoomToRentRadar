using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>What a tap did to the drawing.</summary>
public enum DrawingTap
{
    Added,
    Closed,
    /// <summary>The first point was tapped but the shape breaks a rule, so it stays open.</summary>
    CannotClose,
    TooClose,
    LimitReached,
    Ignored
}

/// <summary>
/// The area being drawn on the map (UC-06, BR-SRCH-07). Immutable: every change returns a new drawing.
/// The rules themselves live in <see cref="GeoPolygon"/>, shared with the server.
/// </summary>
public sealed class MapDrawing
{
    private MapDrawing(IReadOnlyList<GeoPoint> points, bool isClosed)
    {
        Points = points;
        IsClosed = isClosed;
    }

    public static MapDrawing Empty { get; } = new([], false);

    public IReadOnlyList<GeoPoint> Points { get; }

    /// <summary>Closed means finished and valid, ready to search.</summary>
    public bool IsClosed { get; }

    /// <summary><c>null</c> when the points form a valid area.</summary>
    public PolygonIssue? Issue => Points.Count < GeoPolygon.MinVertices
        ? PolygonIssue.VertexCount
        : GeoPolygon.FindIssue(Points);

    /// <summary>
    /// Handles a tap. Tapping the first point (from three points on) closes the area; a tap on the
    /// first or last point is otherwise treated as a repeated touch.
    /// </summary>
    public MapDrawing Tap(GeoPoint point, double toleranceMeters, out DrawingTap result)
    {
        ArgumentNullException.ThrowIfNull(point);

        if (IsClosed)
        {
            result = DrawingTap.Ignored;
            return this;
        }

        var onFirst = Points.Count > 0 && MapGeometry.DistanceMeters(point, Points[0]) <= toleranceMeters;
        if (onFirst && Points.Count >= GeoPolygon.MinVertices)
        {
            var closed = Close();
            result = closed.IsClosed ? DrawingTap.Closed : DrawingTap.CannotClose;
            return closed;
        }

        if (onFirst || (Points.Count > 0 && MapGeometry.DistanceMeters(point, Points[^1]) <= toleranceMeters))
        {
            result = DrawingTap.TooClose;
            return this;
        }

        if (Points.Count >= GeoPolygon.MaxVertices)
        {
            result = DrawingTap.LimitReached;
            return this;
        }

        result = DrawingTap.Added;
        return new MapDrawing([.. Points, point], false);
    }

    /// <summary>Removes the last point; a closed area opens again.</summary>
    public MapDrawing Undo() => Points.Count == 0 ? this : new MapDrawing([.. Points.SkipLast(1)], false);

    /// <summary>Finishes the area when it is valid; otherwise returns the drawing unchanged.</summary>
    public MapDrawing Close() => Issue is null ? new MapDrawing(Points, true) : this;
}
