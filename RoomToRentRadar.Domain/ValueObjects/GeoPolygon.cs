using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.ValueObjects;

/// <summary>
/// A drawn search area (BR-SRCH-07): 3-20 vertices, edges that never cross, touch or overlap, and an
/// area of at most 100 km². The last vertex connects back to the first, which must not be repeated.
/// Geometry runs on a flat kilometre grid centred on the vertices, accurate enough at this size.
/// </summary>
public sealed class GeoPolygon
{
    public const int MinVertices = 3;
    public const int MaxVertices = 20;
    public const double MaxAreaKm2 = 100.0;

    private const double KmPerDegreeLatitude = 110.574;
    private const double KmPerDegreeLongitudeAtEquator = 111.320;

    /// <summary>1 mm: far below the precision of a map tap, far above floating point noise.</summary>
    internal const double ToleranceKm = 1e-6;

    private readonly Projection _projection;

    public IReadOnlyList<GeoPoint> Vertices { get; }

    public double MinLatitude { get; }

    public double MaxLatitude { get; }

    public double MinLongitude { get; }

    public double MaxLongitude { get; }

    public double AreaKm2 { get; }

    /// <summary>The vertices on the kilometre grid, in the same order as <see cref="Vertices"/>.</summary>
    internal IReadOnlyList<(double X, double Y)> PlanarVertices { get; }

    public GeoPolygon(IReadOnlyList<GeoPoint> vertices)
    {
        if (FindIssue(vertices) is { } issue)
        {
            throw new DomainValidationException(Describe(issue));
        }

        var copy = vertices.ToArray();
        _projection = Projection.Around(copy);
        var planar = Array.ConvertAll(copy, v => _projection.ToPlane(v.Latitude, v.Longitude));

        Vertices = Array.AsReadOnly(copy);
        PlanarVertices = planar;
        MinLatitude = copy.Min(v => v.Latitude);
        MaxLatitude = copy.Max(v => v.Latitude);
        MinLongitude = copy.Min(v => v.Longitude);
        MaxLongitude = copy.Max(v => v.Longitude);
        AreaKm2 = ShoelaceAreaKm2(planar);
    }

    /// <summary>
    /// Validates vertex count and builds a <see cref="GeoPolygon"/> from coordinate pairs (BR-SRCH-07).
    /// </summary>
    public static GeoPolygon FromCoordinates(IReadOnlyList<(double Latitude, double Longitude)> coordinates)
    {
        ArgumentNullException.ThrowIfNull(coordinates);

        if (coordinates.Count is < MinVertices or > MaxVertices)
        {
            throw new DomainValidationException(
                $"A search area needs between {MinVertices} and {MaxVertices} points.",
                "VALIDATION_FAILED");
        }

        var points = new GeoPoint[coordinates.Count];
        for (var i = 0; i < coordinates.Count; i++)
        {
            points[i] = new GeoPoint(coordinates[i].Latitude, coordinates[i].Longitude);
        }

        return new GeoPolygon(points);
    }

    /// <summary>
    /// Returns the first rule the vertices break, or <c>null</c> when they form a valid area. The
    /// constructor applies exactly these checks.
    /// </summary>
    public static PolygonIssue? FindIssue(IReadOnlyList<GeoPoint> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);

        // Checked first: it bounds the cost of the pairwise checks below.
        if (vertices.Count is < MinVertices or > MaxVertices)
        {
            return PolygonIssue.VertexCount;
        }

        if (vertices.Any(v => v is null))
        {
            throw new DomainValidationException("A point of the search area is missing.");
        }

        var projection = Projection.Around(vertices);
        var points = vertices.Select(v => projection.ToPlane(v.Latitude, v.Longitude)).ToArray();

        if (HasDuplicateVertex(points))
        {
            return PolygonIssue.DuplicateVertex;
        }

        if (HasTouchingEdges(points) || HasOverlappingNeighbourEdges(points))
        {
            return PolygonIssue.SelfIntersecting;
        }

        var area = ShoelaceAreaKm2(points);
        return area is > 0.0 and <= MaxAreaKm2 ? null : PolygonIssue.AreaOutOfRange;
    }

    internal (double X, double Y) ToPlane(double latitude, double longitude) =>
        _projection.ToPlane(latitude, longitude);

    internal static double DistanceToSegmentKm(
        (double X, double Y) point,
        (double X, double Y) start,
        (double X, double Y) end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared > 0.0
            ? Math.Clamp(((point.X - start.X) * dx + (point.Y - start.Y) * dy) / lengthSquared, 0.0, 1.0)
            : 0.0;

        return double.Hypot(point.X - (start.X + t * dx), point.Y - (start.Y + t * dy));
    }

    private static bool HasDuplicateVertex((double X, double Y)[] points)
    {
        for (var i = 0; i < points.Length; i++)
        {
            for (var j = i + 1; j < points.Length; j++)
            {
                if (double.Hypot(points[i].X - points[j].X, points[i].Y - points[j].Y) <= ToleranceKm)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasTouchingEdges((double X, double Y)[] points)
    {
        var count = points.Length;
        for (var i = 0; i < count; i++)
        {
            // Edge i joins vertex i to vertex i + 1. Neighbouring edges share a vertex by design,
            // so only pairs that are at least one edge apart are compared.
            for (var j = i + 2; j < count; j++)
            {
                if (i == 0 && j == count - 1)
                {
                    continue;
                }

                if (SegmentsTouch(points[i], points[i + 1], points[j], points[(j + 1) % count]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasOverlappingNeighbourEdges((double X, double Y)[] points)
    {
        var count = points.Length;
        for (var i = 0; i < count; i++)
        {
            var previous = points[(i + count - 1) % count];
            var current = points[i];
            var next = points[(i + 1) % count];

            // The path folds back on itself when one far end lies on the other edge. A point in the
            // middle of a straight side passes, because neither far end is on the other edge.
            if (DistanceToSegmentKm(next, previous, current) <= ToleranceKm ||
                DistanceToSegmentKm(previous, current, next) <= ToleranceKm)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SegmentsTouch(
        (double X, double Y) a,
        (double X, double Y) b,
        (double X, double Y) c,
        (double X, double Y) d)
    {
        var crosses = Side(a, b, c) * Side(a, b, d) < 0.0 && Side(c, d, a) * Side(c, d, b) < 0.0;

        return crosses ||
               DistanceToSegmentKm(c, a, b) <= ToleranceKm ||
               DistanceToSegmentKm(d, a, b) <= ToleranceKm ||
               DistanceToSegmentKm(a, c, d) <= ToleranceKm ||
               DistanceToSegmentKm(b, c, d) <= ToleranceKm;
    }

    /// <summary>Positive when <paramref name="point"/> is left of the line, negative when right.</summary>
    private static double Side(
        (double X, double Y) start,
        (double X, double Y) end,
        (double X, double Y) point) =>
        (end.X - start.X) * (point.Y - start.Y) - (end.Y - start.Y) * (point.X - start.X);

    private static double ShoelaceAreaKm2((double X, double Y)[] points)
    {
        var twiceArea = 0.0;
        for (var i = 0; i < points.Length; i++)
        {
            var next = points[(i + 1) % points.Length];
            twiceArea += points[i].X * next.Y - next.X * points[i].Y;
        }

        return Math.Abs(twiceArea) / 2.0;
    }

    private static string Describe(PolygonIssue issue) => issue switch
    {
        PolygonIssue.VertexCount => $"A search area needs between {MinVertices} and {MaxVertices} points.",
        PolygonIssue.DuplicateVertex => "A search area cannot repeat a point.",
        PolygonIssue.SelfIntersecting => "The edges of a search area cannot cross, touch or overlap.",
        PolygonIssue.AreaOutOfRange => $"A search area must cover more than 0 and at most {MaxAreaKm2} km².",
        _ => throw new ArgumentOutOfRangeException(nameof(issue), issue, null)
    };

    private readonly record struct Projection(double OriginLatitude, double OriginLongitude, double KmPerDegreeLongitude)
    {
        public static Projection Around(IReadOnlyList<GeoPoint> vertices)
        {
            var latitude = vertices.Average(v => v.Latitude);
            var longitude = vertices.Average(v => v.Longitude);

            return new Projection(
                latitude,
                longitude,
                KmPerDegreeLongitudeAtEquator * Math.Cos(latitude * Math.PI / 180.0));
        }

        public (double X, double Y) ToPlane(double latitude, double longitude) =>
            ((longitude - OriginLongitude) * KmPerDegreeLongitude,
             (latitude - OriginLatitude) * KmPerDegreeLatitude);
    }
}
