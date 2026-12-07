using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <param name="Position">Null when no position could be read.</param>
/// <param name="ServicesOff">The device's location setting is switched off.</param>
/// <param name="AccuracyMeters">Estimated horizontal accuracy in metres, when reported by the platform.</param>
/// <param name="CourseDegrees">Compass heading in degrees [0, 360), when reported by the platform.</param>
public sealed record LocationReading(
    GeoPoint? Position,
    bool ServicesOff = false,
    double? AccuracyMeters = null,
    double? CourseDegrees = null);

/// <summary>
/// The device location, used only while the app is in the foreground and never stored (BR-LOC-02).
/// </summary>
public interface ILocationService
{
    Task<bool> IsGrantedAsync();

    /// <summary>True only when full precise location is granted (D7: Android coarse/restricted returns false).</summary>
    Task<bool> IsPreciseGrantedAsync();

    /// <summary>Shows the system dialog when the platform still allows it.</summary>
    Task<bool> RequestAsync();

    /// <summary>Android: true after a first refusal, false before asking and once refused for good.</summary>
    bool ShouldShowRationale();

    Task<LocationReading> GetCurrentAsync(CancellationToken ct = default);

    /// <summary>Raised while watching (browsing mode and active guidance).</summary>
    event EventHandler<GeoPoint>? PositionChanged;

    /// <summary>Raised while watching with accuracy and heading metadata (BR-DIR-04).</summary>
    event EventHandler<LocationReading>? ReadingChanged;

    Task StartWatchingAsync(bool highAccuracy = false);

    void StopWatching();

    /// <param name="deviceLocation">True opens the device location setting, false the app's permissions.</param>
    void OpenSettings(bool deviceLocation);
}

public static class LocationPermissionFlow
{
    /// <summary>
    /// BR-LOC-01: after a refused request, true when the system did not even show its dialog, so only
    /// the app settings can change the permission. The rationale flag alone cannot tell this: it is
    /// false before the first request, after "only this time" ran out, and once refused for good.
    /// </summary>
    public static bool NeedsSettings(bool askedBefore, bool rationaleBefore, bool rationaleAfter) =>
        askedBefore && !rationaleBefore && !rationaleAfter;
}
