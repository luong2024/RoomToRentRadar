namespace RoomToRentRadar.Services.Media.Core;

public readonly record struct MotionAngles(double YawDegrees, double PitchDegrees);

/// <summary>
/// Testable abstraction over the device orientation sensor used by the 360° viewer (US03 / T03.2).
/// </summary>
public interface IDeviceMotionService
{
    bool IsSupported { get; }
    bool IsActive { get; }
    event Action<MotionAngles>? ReadingChanged;
    void Start();
    void Stop();
}
