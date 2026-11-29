using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Domain;

/// <summary>US05 AC1 / ADR-006: exact point-in-polygon check; the border counts as inside.</summary>
[TestFixture]
public class PolygonContainmentTests
{
    // An L shape (latitude, longitude): the square from (21.57, 105.79) to (21.60, 105.82)
    // without its north-east block above 21.58 and east of 105.80.
    private static readonly GeoPolygon LShape = new(
    [
        new(21.57, 105.79), new(21.57, 105.82), new(21.58, 105.82),
        new(21.58, 105.80), new(21.60, 105.80), new(21.60, 105.79)
    ]);

    [TestCase(21.575, 105.795, TestName = "inside the corner")]
    [TestCase(21.575, 105.815, TestName = "inside the east arm")]
    [TestCase(21.595, 105.795, TestName = "inside the north arm")]
    public void Contains_PointInside_ReturnsTrue(double latitude, double longitude)
    {
        Assert.That(PolygonContainment.Contains(LShape, latitude, longitude), Is.True);
    }

    [TestCase(21.590, 105.810, TestName = "in the notch")]
    [TestCase(21.565, 105.800, TestName = "south")]
    [TestCase(21.605, 105.795, TestName = "north")]
    [TestCase(21.575, 105.785, TestName = "west on the same row as an edge point")]
    [TestCase(21.575, 105.825, TestName = "east")]
    [TestCase(21.580, 105.825, TestName = "east in line with a horizontal edge")]
    [TestCase(21.580, 105.785, TestName = "west in line with a horizontal edge")]
    [TestCase(21.600, 105.810, TestName = "in line with the top edge but past its end")]
    [TestCase(21.57001, 105.82001, TestName = "just past a corner")]
    public void Contains_PointOutside_ReturnsFalse(double latitude, double longitude)
    {
        Assert.That(PolygonContainment.Contains(LShape, latitude, longitude), Is.False);
    }

    [TestCase(21.570, 105.805, TestName = "on the bottom edge")]
    [TestCase(21.585, 105.790, TestName = "on the west edge")]
    [TestCase(21.580, 105.810, TestName = "on the notch edge")]
    [TestCase(21.570, 105.790, TestName = "on a corner")]
    [TestCase(21.580, 105.800, TestName = "on the inner corner")]
    public void Contains_PointOnTheBorder_ReturnsTrue(double latitude, double longitude)
    {
        Assert.That(PolygonContainment.Contains(LShape, latitude, longitude), Is.True);
    }

    [Test]
    public void Contains_PointOnASlantedEdge_ReturnsTrue()
    {
        var triangle = new GeoPolygon([new(21.57, 105.79), new(21.57, 105.82), new(21.60, 105.79)]);

        Assert.Multiple(() =>
        {
            Assert.That(PolygonContainment.Contains(triangle, 21.585, 105.805), Is.True);
            Assert.That(PolygonContainment.Contains(triangle, 21.5851, 105.8051), Is.False);
        });
    }

    [Test]
    public void Contains_RayThroughAVertex_CountsItOnce()
    {
        // Diamond: a ray going east from the centre or from the west passes exactly through a vertex.
        var diamond = new GeoPolygon(
            [new(21.57, 105.805), new(21.585, 105.82), new(21.60, 105.805), new(21.585, 105.79)]);

        Assert.Multiple(() =>
        {
            Assert.That(PolygonContainment.Contains(diamond, 21.585, 105.805), Is.True);
            Assert.That(PolygonContainment.Contains(diamond, 21.585, 105.780), Is.False);
            Assert.That(PolygonContainment.Contains(diamond, 21.600, 105.790), Is.False);
        });
    }

    [TestCase(double.NaN, 105.8)]
    [TestCase(21.58, double.PositiveInfinity)]
    public void Contains_NonFinitePoint_ReturnsFalse(double latitude, double longitude)
    {
        Assert.That(PolygonContainment.Contains(LShape, latitude, longitude), Is.False);
    }
}
