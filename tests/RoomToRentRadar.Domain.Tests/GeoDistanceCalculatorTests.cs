using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Tests;

public class GeoDistanceCalculatorTests
{
    [Test]
    public void ExactDistance_PreservesPrecisionForRadiusAndOrdering()
    {
        var distance = GeoDistanceCalculator.ExactDistanceKm(0, 0, 0, 1);

        Assert.Multiple(() =>
        {
            Assert.That(distance, Is.EqualTo(111.19492664455873).Within(1e-10));
            Assert.That(distance, Is.GreaterThan(111.19));
            Assert.That(GeoDistanceCalculator.RoundedDistanceKm(0, 0, 0, 1), Is.EqualTo(111.19));
            Assert.That(new GeoLocation(0, 0).ExactDistanceToKm(new GeoLocation(0, 1)), Is.EqualTo(distance));
        });
    }

    [TestCase(0, 0, 0, 0)]
    [TestCase(90, 0, -90, 0)]
    [TestCase(21.5852, 105.8073, 21.59, 105.81)]
    public void ExactDistance_IsSymmetric(double lat1, double lon1, double lat2, double lon2)
    {
        var forward = GeoDistanceCalculator.ExactDistanceKm(lat1, lon1, lat2, lon2);
        Assert.That(forward, Is.EqualTo(GeoDistanceCalculator.ExactDistanceKm(lat2, lon2, lat1, lon1)).Within(1e-10));
        Assert.That(forward, Is.GreaterThanOrEqualTo(0));
    }

    [TestCase(null, 0, 0, 1)]
    [TestCase(0, null, 0, 1)]
    [TestCase(0, 0, null, 1)]
    [TestCase(0, 0, 0, null)]
    public void RoundedDistance_MissingCoordinateReturnsNull(double? lat1, double? lon1, double? lat2, double? lon2)
    {
        Assert.That(GeoDistanceCalculator.RoundedDistanceKm(lat1, lon1, lat2, lon2), Is.Null);
    }
}
