using RoomToRentRadar.UseCases.Amenities;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class AmenityDistanceFormatterTests
{
    [TestCase(0d, "~0 m")]
    [TestCase(0.4296d, "~430 m")]
    [TestCase(0.45d, "~450 m")]
    [TestCase(0.9994d, "~999 m")]
    [TestCase(0.9996d, "~1.0 km")]
    [TestCase(1d, "~1.0 km")]
    [TestCase(1.2d, "~1.2 km")]
    [TestCase(1.27d, "~1.3 km")]
    [TestCase(3.04d, "~3.0 km")]
    public void Format_UsesApproximateMeterAndKilometerText(double distanceKm, string expected)
    {
        Assert.That(AmenityDistanceFormatter.Format(distanceKm), Is.EqualTo(expected));
    }
}
