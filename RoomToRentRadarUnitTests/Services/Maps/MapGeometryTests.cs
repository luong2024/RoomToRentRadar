using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>BR-SRCH-09 quick radius and BR-SRCH-10 search this area.</summary>
[TestFixture]
public class MapGeometryTests
{
    private static readonly GeoPoint Ictu = new(21.5851, 105.8066);
    private static readonly GeoPoint Tnut = new(21.54954, 105.84350);

    [Test]
    public void RadiusOptions_MatchTheRule()
    {
        Assert.That(MapGeometry.RadiusOptionsMeters, Is.EqualTo(new[] { 300, 500, 1000, 2000, 3000 }));
    }

    [Test]
    public void DistanceMeters_AgreesWithTheGreatCircleDistance()
    {
        var other = new GeoPoint(21.5900, 105.8120);

        var distance = MapGeometry.DistanceMeters(Ictu, other);

        Assert.That(distance, Is.EqualTo(GreatCircleMeters(Ictu, other)).Within(1.0).Percent);
    }

    [TestCase(300)]
    [TestCase(500)]
    [TestCase(1000)]
    [TestCase(2000)]
    [TestCase(3000)]
    public void CircleAround_TwentyPointsAtTheRadiusFormAValidArea(int radius)
    {
        foreach (var campus in new[] { Ictu, Tnut })
        {
            var circle = MapGeometry.CircleAround(campus, radius);

            Assert.Multiple(() =>
            {
                Assert.That(circle, Has.Count.EqualTo(20));
                Assert.That(GeoPolygon.FindIssue(circle), Is.Null);
                Assert.That(
                    circle.Select(p => GreatCircleMeters(campus, p)),
                    Is.All.EqualTo((double)radius).Within(1.0).Percent);
            });
        }
    }

    [Test]
    public void ViewportArea_AScreenSizedRectangle_GivesItsFourCorners()
    {
        var viewport = new MapViewport(new GeoPoint(21.57, 105.79), new GeoPoint(21.60, 105.82));

        var area = MapGeometry.ViewportArea(viewport);

        Assert.That(area, Is.EqualTo(new GeoPoint[]
        {
            new(21.57, 105.79), new(21.57, 105.82), new(21.60, 105.82), new(21.60, 105.79)
        }));
    }

    [TestCase(21.0, 105.0, 22.0, 106.0, TestName = "larger than 100 km2")]
    [TestCase(21.58, 105.80, 21.58, 105.81, TestName = "no height")]
    public void ViewportArea_ThatCannotBeSearched_IsNull(double south, double west, double north, double east)
    {
        var viewport = new MapViewport(new GeoPoint(south, west), new GeoPoint(north, east));

        Assert.That(MapGeometry.ViewportArea(viewport), Is.Null);
    }

    [TestCase(0.0, 0.0, 1.0, false, TestName = "same place")]
    [TestCase(0.001, 0.001, 1.0, false, TestName = "small nudge")]
    [TestCase(0.0, 0.01, 1.0, true, TestName = "panned a third of the width")]
    [TestCase(0.01, 0.0, 1.0, true, TestName = "panned a third of the height")]
    [TestCase(0.0, 0.0, 1.5, true, TestName = "zoomed out")]
    [TestCase(0.0, 0.0, 0.6, true, TestName = "zoomed in")]
    public void HasMovedFrom_OnlyCountsAClearMove(double northShift, double eastShift, double zoom, bool expected)
    {
        var searched = Around(21.585, 105.806, 0.015);
        var current = Around(21.585 + northShift, 105.806 + eastShift, 0.015 * zoom);

        Assert.That(MapGeometry.HasMovedFrom(searched, current), Is.EqualTo(expected));
    }

    private static MapViewport Around(double latitude, double longitude, double half) => new(
        new GeoPoint(latitude - half, longitude - half),
        new GeoPoint(latitude + half, longitude + half));

    private static double GreatCircleMeters(GeoPoint a, GeoPoint b)
    {
        static double Radians(double degrees) => degrees * Math.PI / 180.0;
        var h = Math.Pow(Math.Sin(Radians(b.Latitude - a.Latitude) / 2), 2) +
                Math.Cos(Radians(a.Latitude)) * Math.Cos(Radians(b.Latitude)) *
                Math.Pow(Math.Sin(Radians(b.Longitude - a.Longitude) / 2), 2);
        return 2 * 6_371_000 * Math.Asin(Math.Sqrt(h));
    }

    [Test]
    public void WidthMeters_OfAWorldWideScreen_IsNotTheShortWayRound()
    {
        var world = new MapViewport(new GeoPoint(-60, -170), new GeoPoint(60, 170));

        Assert.That(MapGeometry.WidthMeters(world), Is.GreaterThan(30_000_000));
    }
}
