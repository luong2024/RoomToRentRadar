using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Services.Maps.Core;

/// <param name="Position">Null when no position could be read.</param>
/// <param name="ServicesOff">The device's location setting is switched off.</param>
public sealed record LocationReading(GeoPoint? Position, bool ServicesOff = false);

/// <summary>
/// The device location, used only while the app is in the foreground and never stored (BR-LOC-02).
/// </summary>
public interface ILocationService
{
    Task<bool> IsGrantedAsync();

    /// <summary>Shows the system dialog when the platform still allows it.</summary>
    Task<bool> RequestAsync();

    /// <summary>Android: true after a first refusal, false before asking and once refused for good.</summary>
    bool ShouldShowRationale();

    Task<LocationReading> GetCurrentAsync(CancellationToken ct = default);

    /// <summary>Raised while watching.</summary>
    event EventHandler<GeoPoint>? PositionChanged;

    Task StartWatchingAsync();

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
