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
/// The area drawn on the map (UC-06, BR-SRCH-07). Immutable: every change returns a new drawing that
/// remembers the one before it, so changes can be undone one at a time. The rules themselves live in
/// <see cref="GeoPolygon"/>, shared with the server.
/// </summary>
public sealed class MapDrawing
{
    // The drawing before the last change; null when there is nothing to undo.
    private readonly MapDrawing? _previous;

    private MapDrawing(IReadOnlyList<GeoPoint> points, bool isClosed, MapDrawing? previous)
    {
        Points = points;
        IsClosed = isClosed;
        _previous = previous;
    }

    public static MapDrawing Empty { get; } = new([], false, null);

    public IReadOnlyList<GeoPoint> Points { get; }

    public bool CanUndo => _previous is not null;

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
        return new MapDrawing([.. Points, point], false, this);
    }

    /// <summary>
    /// Puts one point somewhere else (UC-06 A5). The result may break a rule, which <see cref="Issue"/>
    /// reports; the area is open until it is closed again.
    /// </summary>
    public MapDrawing Move(int index, GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(point);

        if (index < 0 || index >= Points.Count || Points[index] == point)
        {
            return this;
        }

        var points = Points.ToArray();
        points[index] = point;
        return new MapDrawing(points, false, this);
    }

    /// <summary>Takes back the last added or moved point; a closed area opens again.</summary>
    public MapDrawing Undo() =>
        _previous is null ? this : new MapDrawing(_previous.Points, false, _previous._previous);

    /// <summary>Opens a finished area to reshape it; undo goes no further back than this.</summary>
    public MapDrawing StartEditing() => new(Points, false, null);

    /// <summary>Finishes the area when it is valid; otherwise returns the drawing unchanged.</summary>
    public MapDrawing Close() => Issue is null ? new MapDrawing(Points, true, _previous) : this;
}
