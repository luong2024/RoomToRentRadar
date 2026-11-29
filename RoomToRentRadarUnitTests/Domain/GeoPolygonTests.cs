using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>BR-SRCH-07 / UC-06 E1: a search area is a simple polygon of 3-20 points, at most 100 km².</summary>
[TestFixture]
public class GeoPolygonTests
{
    private const double CenterLat = 21.5851;
    private const double CenterLng = 105.8066;

    [TestCase(21.5851, 105.8066)]
    [TestCase(-90.0, -180.0)]
    [TestCase(90.0, 180.0)]
    public void GeoPoint_ValidCoordinates_AreKept(double latitude, double longitude)
    {
        var point = new GeoPoint(latitude, longitude);

        Assert.Multiple(() =>
        {
            Assert.That(point.Latitude, Is.EqualTo(latitude));
            Assert.That(point.Longitude, Is.EqualTo(longitude));
        });
    }

    [TestCase(double.NaN, 105.0)]
    [TestCase(21.0, double.NaN)]
    [TestCase(double.PositiveInfinity, 105.0)]
    [TestCase(21.0, double.NegativeInfinity)]
    [TestCase(90.000001, 105.0)]
    [TestCase(-90.000001, 105.0)]
    [TestCase(21.0, 180.000001)]
    [TestCase(21.0, -180.000001)]
    public void GeoPoint_NonFiniteOrOutOfRange_Throws(double latitude, double longitude)
    {
        Assert.That(() => new GeoPoint(latitude, longitude), Throws.TypeOf<DomainValidationException>());
    }

    [TestCase(3)]
    [TestCase(4)]
    [TestCase(20)]
    public void Constructor_VertexCountWithinRange_Accepts(int count)
    {
        var polygon = new GeoPolygon(RegularPolygon(count, radiusKm: 1.0));

        Assert.That(polygon.Vertices, Has.Count.EqualTo(count));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(21)]
    [TestCase(10_000)]
    public void Constructor_VertexCountOutOfRange_Rejects(int count)
    {
        AssertRejected(RegularPolygon(count, radiusKm: 1.0), PolygonIssue.VertexCount);
    }

    [Test]
    public void Constructor_BowTie_RejectsAsSelfIntersecting()
    {
        AssertRejected(Km((0, 0), (1, 1), (1, 0), (0, 1)), PolygonIssue.SelfIntersecting);
    }

    [Test]
    public void Constructor_CrossingStar_RejectsAsSelfIntersecting()
    {
        // A pentagram: every edge crosses two others although no three points are in line.
        var outer = RegularPolygon(5, radiusKm: 1.0);
        AssertRejected(
            [outer[0], outer[2], outer[4], outer[1], outer[3]],
            PolygonIssue.SelfIntersecting);
    }

    [Test]
    public void Constructor_VertexTouchingAnotherEdge_RejectsAsSelfIntersecting()
    {
        // (1, 0) lies on the bottom edge (0,0)-(2,0) without being one of its ends.
        AssertRejected(Km((0, 0), (2, 0), (2, 2), (1, 0), (0, 2)), PolygonIssue.SelfIntersecting);
    }

    [Test]
    public void Constructor_SpikeFoldingBackOnItsEdge_RejectsAsSelfIntersecting()
    {
        AssertRejected(Km((0, 0), (2, 0), (1, 0), (1, 1)), PolygonIssue.SelfIntersecting);
    }

    [Test]
    public void Constructor_ThreePointsInLine_RejectsAsSelfIntersecting()
    {
        AssertRejected(Km((0, 0), (1, 0), (2, 0)), PolygonIssue.SelfIntersecting);
    }

    [Test]
    public void Constructor_RepeatedVertex_RejectsAsDuplicate()
    {
        AssertRejected(Km((0, 0), (1, 0), (1, 0), (0, 1)), PolygonIssue.DuplicateVertex);
    }

    [Test]
    public void Constructor_ClosingPointRepeatsTheFirst_RejectsAsDuplicate()
    {
        AssertRejected(Km((0, 0), (1, 0), (1, 1), (0, 0)), PolygonIssue.DuplicateVertex);
    }

    [Test]
    public void Constructor_ConcaveShape_Accepts()
    {
        var polygon = new GeoPolygon(Km((0, 0), (3, 0), (3, 1), (1, 1), (1, 3), (0, 3)));

        Assert.That(polygon.AreaKm2, Is.EqualTo(5.0).Within(0.001));
    }

    [Test]
    public void Constructor_ClockwiseAndCounterClockwise_GiveTheSameArea()
    {
        var counterClockwise = Km((0, 0), (2, 0), (2, 2), (0, 2));
        var clockwise = counterClockwise.Reverse().ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(new GeoPolygon(counterClockwise).AreaKm2, Is.EqualTo(4.0).Within(0.001));
            Assert.That(new GeoPolygon(clockwise).AreaKm2, Is.EqualTo(4.0).Within(0.001));
        });
    }

    [Test]
    public void Constructor_ExtraPointInTheMiddleOfASide_Accepts()
    {
        var polygon = new GeoPolygon(Km((0, 0), (1, 0), (2, 0), (2, 2), (0, 2)));

        Assert.That(polygon.AreaKm2, Is.EqualTo(4.0).Within(0.001));
    }

    [Test]
    public void Constructor_AreaJustUnderTheLimit_Accepts()
    {
        var side = Math.Sqrt(99.0);

        var polygon = new GeoPolygon(Km((0, 0), (side, 0), (side, side), (0, side)));

        Assert.That(polygon.AreaKm2, Is.EqualTo(99.0).Within(0.05));
    }

    [Test]
    public void Constructor_AreaOverTheLimit_Rejects()
    {
        var side = Math.Sqrt(101.0);

        AssertRejected(Km((0, 0), (side, 0), (side, side), (0, side)), PolygonIssue.AreaOutOfRange);
    }

    [Test]
    public void Constructor_ExposesBoundingBoxAndKeepsVertexOrder()
    {
        GeoPoint[] vertices =
        [
            new(21.58, 105.81), new(21.57, 105.80), new(21.59, 105.79)
        ];

        var polygon = new GeoPolygon(vertices);

        Assert.Multiple(() =>
        {
            Assert.That(polygon.MinLatitude, Is.EqualTo(21.57));
            Assert.That(polygon.MaxLatitude, Is.EqualTo(21.59));
            Assert.That(polygon.MinLongitude, Is.EqualTo(105.79));
            Assert.That(polygon.MaxLongitude, Is.EqualTo(105.81));
            Assert.That(polygon.Vertices, Is.EqualTo(vertices));
        });
    }

    [Test]
    public void Constructor_LaterChangesToTheSourceList_DoNotChangeThePolygon()
    {
        var source = RegularPolygon(3, radiusKm: 1.0).ToList();
        var polygon = new GeoPolygon(source);

        source.Clear();

        Assert.That(polygon.Vertices, Has.Count.EqualTo(3));
    }

    [Test]
    public void Constructor_MissingVertex_ThrowsDomainValidation()
    {
        GeoPoint[] vertices = [new(21.57, 105.79), null!, new(21.60, 105.79)];

        Assert.That(() => new GeoPolygon(vertices), Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public void FindIssue_ValidPolygon_ReturnsNull()
    {
        Assert.That(GeoPolygon.FindIssue(RegularPolygon(5, radiusKm: 1.0)), Is.Null);
    }

    /// <summary>Builds vertices from offsets in km (east, north) around ICTU.</summary>
    private static GeoPoint[] Km(params (double East, double North)[] offsets) =>
        offsets
            .Select(o => new GeoPoint(
                CenterLat + o.North / 110.574,
                CenterLng + o.East / (111.320 * Math.Cos(CenterLat * Math.PI / 180.0))))
            .ToArray();

    private static GeoPoint[] RegularPolygon(int count, double radiusKm) =>
        Km(Enumerable.Range(0, count)
            .Select(i => (
                radiusKm * Math.Cos(2.0 * Math.PI * i / count),
                radiusKm * Math.Sin(2.0 * Math.PI * i / count)))
            .ToArray());

    private static void AssertRejected(IReadOnlyList<GeoPoint> vertices, PolygonIssue expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(GeoPolygon.FindIssue(vertices), Is.EqualTo(expected));
            Assert.That(
                () => new GeoPolygon(vertices),
                Throws.TypeOf<DomainValidationException>().With.Property("ErrorCode").Null,
                "a null code maps to VALIDATION_FAILED (ADR-012)");
        });
    }
}
