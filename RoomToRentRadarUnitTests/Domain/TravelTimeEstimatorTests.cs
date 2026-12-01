using RoomToRentRadar.Domain.Services;

namespace RoomToRentRadarUnitTests.Domain;

[TestFixture]
public class TravelTimeEstimatorTests
{
    [Test]
    public void EstimateRoadLegs_ZeroOrSubMinimumDistance_ClampsToMinimumMetersAndSeconds()
    {
        var (drivingMeters, drivingSeconds, walkingMeters, walkingSeconds) = TravelTimeEstimator.EstimateRoadLegs(0.0);

        Assert.Multiple(() =>
        {
            Assert.That(drivingMeters, Is.EqualTo(260));
            Assert.That(drivingSeconds, Is.EqualTo(60));
            Assert.That(walkingMeters, Is.EqualTo(230));
            Assert.That(walkingSeconds, Is.EqualTo(166));
        });
    }

    [Test]
    public void EstimateRoadLegs_TypicalDistance_ComputesDeterministicRoadAndWalkingLegs()
    {
        var (drivingMeters, drivingSeconds, walkingMeters, walkingSeconds) = TravelTimeEstimator.EstimateRoadLegs(1.5);

        Assert.Multiple(() =>
        {
            Assert.That(drivingMeters, Is.EqualTo(1950));
            Assert.That(drivingSeconds, Is.EqualTo(234));
            Assert.That(walkingMeters, Is.EqualTo(1725));
            Assert.That(walkingSeconds, Is.EqualTo(1242));
        });
    }

    [TestCase(-0.1)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void EstimateRoadLegs_InvalidDistance_ThrowsArgumentOutOfRangeException(double straightLineKm)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TravelTimeEstimator.EstimateRoadLegs(straightLineKm));
    }

    [Test]
    public void EstimateBusDurationSeconds_ValidDrivingSeconds_AppliesFactorAndOverhead()
    {
        // BR-TRV-02: 300 * 1.6 + 600 = 1080
        Assert.That(TravelTimeEstimator.EstimateBusDurationSeconds(300), Is.EqualTo(1080));
        Assert.That(TravelTimeEstimator.EstimateBusDurationSeconds(0), Is.EqualTo(600));
    }

    [Test]
    public void EstimateBusDurationSeconds_NegativeDuration_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TravelTimeEstimator.EstimateBusDurationSeconds(-1));
    }
}
