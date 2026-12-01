using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadarUnitTests.Services.Maps;

/// <summary>SCR-MAP-02: the whole route stays between the from/to bar and the bottom sheet.</summary>
[TestFixture]
public class RouteCameraTests
{
    private const double MetersPerDegreeLatitude = 110_574.0;
    private const double Aspect = 2.0;

    [TestCase(1000, 100)]
    [TestCase(100, 1000)]
    [TestCase(600, 600)]
    public void Fit_ShowsEveryPointBetweenThePanels(double eastMeters, double northMeters)
    {
        GeoPoint[] route = [Offset(0, 0), Offset(eastMeters / 2, northMeters), Offset(eastMeters, northMeters / 2)];

        var (center, width) = RouteCamera.Fit(route, Aspect);

        var height = width * Aspect;
        var top = center.Latitude + height / 2 / MetersPerDegreeLatitude;
        Assert.Multiple(() =>
        {
            foreach (var point in route)
            {
                var (east, _) = MapGeometry.OffsetMeters(center, point);
                var fromTop = (top - point.Latitude) * MetersPerDegreeLatitude / height;
                Assert.That(Math.Abs(east), Is.LessThan(width / 2));
                // 0.24 of the screen is under the top bar and 0.34 under the sheet.
                Assert.That(fromTop, Is.InRange(0.24, 0.66));
            }
        });
    }

    [Test]
    public void Fit_UnderATallerSheet_KeepsTheRouteHigher()
    {
        GeoPoint[] route = [Offset(0, 0), Offset(100, 1000)];

        var (center, width) = RouteCamera.Fit(route, Aspect, RouteCamera.TallSheetShare);

        var height = width * Aspect;
        var top = center.Latitude + height / 2 / MetersPerDegreeLatitude;
        Assert.Multiple(() =>
        {
            foreach (var point in route)
            {
                var fromTop = (top - point.Latitude) * MetersPerDegreeLatitude / height;
                // 0.46 of the screen is under the taller sheet.
                Assert.That(fromTop, Is.InRange(0.24, 0.54));
            }
        });
    }

    [Test]
    public void Fit_ARouteOfAFewMetres_KeepsAUsableZoom()
    {
        var (_, width) = RouteCamera.Fit([Offset(0, 0), Offset(3, 3)], Aspect);

        Assert.That(width, Is.EqualTo(200));
    }

    [TestCase(0)]
    [TestCase(double.NaN)]
    public void Fit_WithoutAKnownScreenShape_UsesTheDefault(double aspect)
    {
        GeoPoint[] route = [Offset(0, 0), Offset(0, 1000)];

        Assert.That(RouteCamera.Fit(route, aspect), Is.EqualTo(RouteCamera.Fit(route, RouteCamera.DefaultAspect)));
    }

    [Test]
    public void Fit_WithoutPoints_Throws() =>
        Assert.That(() => RouteCamera.Fit([], Aspect), Throws.ArgumentException);

    private static GeoPoint Offset(double eastMeters, double northMeters)
    {
        var metersPerDegreeLongitude = 111_320.0 * Math.Cos(21.5851 * Math.PI / 180.0);
        return new GeoPoint(
            21.5851 + northMeters / MetersPerDegreeLatitude, 105.8066 + eastMeters / metersPerDegreeLongitude);
    }
}
