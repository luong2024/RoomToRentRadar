namespace RoomToRentRadar.Domain.Services;

/// <summary>
/// Pure domain calculations for travel time estimation (BR-TRV-01, BR-TRV-02, ADR-007).
/// Shared by application use cases and deterministic development mocks.
/// </summary>
public static class TravelTimeEstimator
{
    public const double DrivingDetourFactor = 1.3;
    public const double WalkingDetourFactor = 1.15;
    public const double MotorbikeSpeedKmPerHour = 30.0;
    public const double WalkingSpeedKmPerHour = 5.0;
    public const double BusDurationFactor = 1.6;
    public const int BusOverheadSeconds = 600;

    /// <summary>
    /// Computes deterministic road/walking distances and durations from straight-line Haversine km.
    /// </summary>
    public static (int DrivingMeters, int DrivingSeconds, int WalkingMeters, int WalkingSeconds) EstimateRoadLegs(
        double straightLineKm)
    {
        if (!double.IsFinite(straightLineKm) || straightLineKm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(straightLineKm), "Straight-line distance must be finite and non-negative.");
        }

        var effectiveKm = Math.Max(0.2, straightLineKm);
        var drivingMeters = Math.Max(200, (int)Math.Round(effectiveKm * DrivingDetourFactor * 1000.0, MidpointRounding.AwayFromZero));
        var drivingSeconds = Math.Max(60, (int)Math.Round((drivingMeters / 1000.0) / MotorbikeSpeedKmPerHour * 3600.0, MidpointRounding.AwayFromZero));

        var walkingMeters = Math.Max(150, (int)Math.Round(effectiveKm * WalkingDetourFactor * 1000.0, MidpointRounding.AwayFromZero));
        var walkingSeconds = Math.Max(120, (int)Math.Round((walkingMeters / 1000.0) / WalkingSpeedKmPerHour * 3600.0, MidpointRounding.AwayFromZero));

        return (drivingMeters, drivingSeconds, walkingMeters, walkingSeconds);
    }

    /// <summary>
    /// BR-TRV-02: Bus duration = driving duration * 1.6 + 10 minutes (600 seconds).
    /// </summary>
    public static int EstimateBusDurationSeconds(int drivingDurationSeconds)
    {
        if (drivingDurationSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(drivingDurationSeconds), "Driving duration must be non-negative.");
        }

        return (int)Math.Round(drivingDurationSeconds * BusDurationFactor, MidpointRounding.AwayFromZero) + BusOverheadSeconds;
    }
}
