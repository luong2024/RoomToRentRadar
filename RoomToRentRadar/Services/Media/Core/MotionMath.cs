using System;

namespace RoomToRentRadar.Services.Media.Core;

/// <summary>
/// Pure quaternion math for the 360° motion control (US03 / ADR-008). The MAUI orientation
/// quaternion uses an East-North-Up earth frame; the back camera looks along device -Z.
/// </summary>
public static class MotionMath
{
    private const double DegreesPerRadian = 180d / Math.PI;
    private const double MaxPitchDegrees = 85d;

    public static MotionAngles FromQuaternion(double x, double y, double z, double w, bool invert = false)
    {
        if (invert)
        {
            x = -x;
            y = -y;
            z = -z;
        }

        // Camera forward in the earth frame: R(q) * (0, 0, -1).
        var forwardX = -2d * ((x * z) + (w * y));
        var forwardY = -2d * ((y * z) - (w * x));
        var forwardZ = -(1d - (2d * ((x * x) + (y * y))));

        var yaw = Math.Atan2(forwardX, forwardY) * DegreesPerRadian;
        var pitch = Math.Asin(Math.Clamp(forwardZ, -1d, 1d)) * DegreesPerRadian;

        return new MotionAngles(NormalizeDegrees(yaw), Math.Clamp(pitch, -MaxPitchDegrees, MaxPitchDegrees));
    }

    /// <summary>World-up component of the device's screen-up axis; used to detect inverted quaternion conventions.</summary>
    public static double UpComponent(double x, double y, double z, double w) =>
        2d * ((y * z) + (w * x));

    public static double NormalizeDegrees(double degrees)
    {
        var normalized = degrees % 360d;
        return normalized < 0d ? normalized + 360d : normalized;
    }
}
