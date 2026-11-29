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

/// <summary>What the "my location" button should do.</summary>
public enum LocateAction
{
    Center,
    Ask,
    OpenAppSettings
}

public static class LocationPermissionFlow
{
    /// <summary>
    /// BR-LOC-01. <paramref name="rationale"/> alone cannot tell "never asked" from "refused for good",
    /// so the app remembers whether it has asked.
    /// </summary>
    public static LocateAction Decide(bool granted, bool askedBefore, bool rationale)
    {
        if (granted)
        {
            return LocateAction.Center;
        }

        return !askedBefore || rationale ? LocateAction.Ask : LocateAction.OpenAppSettings;
    }
}
