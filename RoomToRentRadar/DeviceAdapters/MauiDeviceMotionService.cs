using System.Diagnostics;
using Microsoft.Maui.Devices.Sensors;
using RoomToRentRadar.Services.Media.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// Wraps MAUI Essentials' orientation sensor so the 360° viewer can steer the panorama
/// with the phone (US03 / BR-MED-05). Unsupported devices and emulators simply stay inactive.
/// </summary>
public sealed class MauiDeviceMotionService : IDeviceMotionService
{
    /// <summary>Low-pass weight of the newest reading (0.8 * previous + 0.2 * current).</summary>
    private const double NewReadingWeight = 0.2;
    private const double SignDetectionThreshold = 0.25d;

    private readonly IOrientationSensor? _sensor;

    private bool _isActive;
    private bool _hasReading;
    private bool _hasOrientationSign;
    private bool _invertOrientation;
    private double _yawDegrees;
    private double _pitchDegrees;

    public MauiDeviceMotionService()
    {
        try
        {
            _sensor = OrientationSensor.Default;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Orientation sensor unavailable: {ex.Message}");
            _sensor = null;
        }
    }

    public bool IsSupported
    {
        get
        {
            try
            {
                return _sensor?.IsSupported == true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Orientation sensor support check failed: {ex.Message}");
                return false;
            }
        }
    }

    public bool IsActive => _isActive;

    public event Action<MotionAngles>? ReadingChanged;

    public void Start()
    {
        if (_isActive || _sensor is null || !IsSupported)
        {
            return;
        }

        try
        {
            _hasOrientationSign = false;
            _sensor.ReadingChanged += OnReadingChanged;
            _sensor.Start(SensorSpeed.Game);
            _isActive = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Orientation sensor start failed: {ex.Message}");
            try
            {
                _sensor.ReadingChanged -= OnReadingChanged;
            }
            catch (Exception unsubscribeError)
            {
                Debug.WriteLine($"Orientation sensor cleanup failed: {unsubscribeError.Message}");
            }

            _isActive = false;
        }
    }

    public void Stop()
    {
        if (!_isActive || _sensor is null)
        {
            return;
        }

        _isActive = false;

        try
        {
            _sensor.ReadingChanged -= OnReadingChanged;
            _sensor.Stop();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Orientation sensor stop failed: {ex.Message}");
        }

        _hasReading = false;
        _hasOrientationSign = false;
    }

    private void OnReadingChanged(object? sender, OrientationSensorChangedEventArgs e)
    {
        try
        {
            var reading = e.Reading.Orientation;
            var up = MotionMath.UpComponent(reading.X, reading.Y, reading.Z, reading.W);

            // MAUI exposes the same quaternion convention on Android and iOS; detect a reversed
            // convention from the screen-up axis while the phone is roughly upright.
            if (!_hasOrientationSign || Math.Abs(up) >= SignDetectionThreshold)
            {
                _invertOrientation = up < 0d;
                _hasOrientationSign = true;
            }

            var angles = MotionMath.FromQuaternion(reading.X, reading.Y, reading.Z, reading.W, _invertOrientation);
            var yaw = angles.YawDegrees;
            var pitch = angles.PitchDegrees;

            if (_hasReading)
            {
                // Smooth yaw along the shortest arc so 359° -> 1° does not spin the camera.
                var yawDelta = NormalizeDelta(yaw - _yawDegrees);
                _yawDegrees = MotionMath.NormalizeDegrees(_yawDegrees + (yawDelta * NewReadingWeight));
                _pitchDegrees += (pitch - _pitchDegrees) * NewReadingWeight;
            }
            else
            {
                _yawDegrees = yaw;
                _pitchDegrees = pitch;
                _hasReading = true;
            }

            ReadingChanged?.Invoke(new MotionAngles(_yawDegrees, _pitchDegrees));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Orientation reading failed: {ex.Message}");
        }
    }

    private static double NormalizeDelta(double degrees)
    {
        var normalized = degrees % 360d;
        if (normalized > 180d)
        {
            normalized -= 360d;
        }
        else if (normalized < -180d)
        {
            normalized += 360d;
        }

        return normalized;
    }
}
