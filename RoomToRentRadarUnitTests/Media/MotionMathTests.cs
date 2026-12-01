using NUnit.Framework;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadarUnitTests.Media;

[TestFixture]
public class MotionMathTests
{
    [Test]
    public void FromQuaternion_WhenPhoneIsUprightFacingNorth_ReturnsZeroYawAndPitch()
    {
        // Rx(90°) maps device-up to world-up for a portrait phone held upright.
        var angles = MotionMath.FromQuaternion(0.70710678, 0, 0, 0.70710678);

        Assert.That(angles.YawDegrees, Is.EqualTo(0).Within(0.5));
        Assert.That(angles.PitchDegrees, Is.EqualTo(0).Within(0.5));
    }

    [Test]
    public void FromQuaternion_WhenPanningRight45Degrees_ChangesYawOnly()
    {
        // Rz(-45°) * Rx(90°): camera faces north-east.
        var angles = MotionMath.FromQuaternion(0.65328148, -0.27059805, -0.27059805, 0.65328148);

        Assert.That(angles.YawDegrees, Is.EqualTo(45).Within(0.5));
        Assert.That(angles.PitchDegrees, Is.EqualTo(0).Within(0.5));
    }

    [Test]
    public void FromQuaternion_WhenTiltingUp30Degrees_ChangesPitchOnly()
    {
        // Rx(120°) tilts the upright camera 30° above the horizon.
        var angles = MotionMath.FromQuaternion(0.86602540, 0, 0, 0.5);

        Assert.That(angles.YawDegrees, Is.EqualTo(0).Within(0.5));
        Assert.That(angles.PitchDegrees, Is.EqualTo(30).Within(0.5));
    }

    [Test]
    public void UpComponent_DetectsInvertedQuaternionConvention()
    {
        Assert.That(MotionMath.UpComponent(0.70710678, 0, 0, 0.70710678), Is.EqualTo(1).Within(0.001));
        Assert.That(MotionMath.UpComponent(-0.70710678, 0, 0, 0.70710678), Is.EqualTo(-1).Within(0.001));
    }

    [Test]
    public void FromQuaternion_WithInvertedConvention_StillReturnsZeroForUprightNorth()
    {
        var angles = MotionMath.FromQuaternion(-0.70710678, 0, 0, 0.70710678, invert: true);

        Assert.That(angles.YawDegrees, Is.EqualTo(0).Within(0.5));
        Assert.That(angles.PitchDegrees, Is.EqualTo(0).Within(0.5));
    }
}
