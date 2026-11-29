using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices.Sensors;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// <see cref="ILocationService"/> over the platform permissions and geolocation. Positions are handed to
/// the screen only: never stored or logged (BR-LOC-02).
/// </summary>
public sealed class MauiLocationService : ILocationService
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(5);

    private readonly ILogger<MauiLocationService> _logger;
    private bool _watchWanted;
    private bool _watchStarting;

    public MauiLocationService(ILogger<MauiLocationService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        Geolocation.Default.LocationChanged += OnLocationChanged;
    }

    public event EventHandler<GeoPoint>? PositionChanged;

    public Task<bool> IsGrantedAsync() => MainThread.InvokeOnMainThreadAsync(async () =>
        IsUsable(await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>()));

    public Task<bool> RequestAsync() => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        try
        {
            return IsUsable(await Permissions.RequestAsync<Permissions.LocationWhenInUse>());
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The location permission could not be requested.");
            return false;
        }
    });

    public bool ShouldShowRationale() => Permissions.ShouldShowRationale<Permissions.LocationWhenInUse>();

    public async Task<LocationReading> GetCurrentAsync(CancellationToken ct = default)
    {
        try
        {
            var location = await Geolocation.Default.GetLocationAsync(
                    new GeolocationRequest(GeolocationAccuracy.Medium, ReadTimeout), ct)
                ?? await Geolocation.Default.GetLastKnownLocationAsync();
            return new LocationReading(location is null ? null : ToPoint(location));
        }
        catch (FeatureNotEnabledException)
        {
            return new LocationReading(null, ServicesOff: true);
        }
        catch (Exception exception)
        {
            // The map works without a position, so a failed read is never fatal.
            _logger.LogWarning(exception, "The device location could not be read.");
            return new LocationReading(null);
        }
    }

    public async Task StartWatchingAsync()
    {
        _watchWanted = true;
        if (_watchStarting || Geolocation.Default.IsListeningForeground)
        {
            return;
        }

        _watchStarting = true;
        try
        {
            await Geolocation.Default.StartListeningForegroundAsync(
                new GeolocationListeningRequest(GeolocationAccuracy.Medium, WatchInterval));
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The device location could not be watched.");
        }
        finally
        {
            _watchStarting = false;
        }

        // The page may have been left while the platform was still starting.
        if (!_watchWanted)
        {
            StopWatching();
        }
    }

    public void StopWatching()
    {
        _watchWanted = false;
        if (Geolocation.Default.IsListeningForeground)
        {
            Geolocation.Default.StopListeningForeground();
        }
    }

    public void OpenSettings(bool deviceLocation)
    {
#if ANDROID
        if (deviceLocation)
        {
            try
            {
                var intent = new Android.Content.Intent(Android.Provider.Settings.ActionLocationSourceSettings);
                intent.AddFlags(Android.Content.ActivityFlags.NewTask);
                Android.App.Application.Context.StartActivity(intent);
                return;
            }
            catch (Android.Content.ActivityNotFoundException exception)
            {
                // Some devices have no such screen; the app settings are the next best place.
                _logger.LogWarning(exception, "The location settings could not be opened.");
            }
        }
#endif
        AppInfo.Current.ShowSettingsUI();
    }

    private void OnLocationChanged(object? sender, GeolocationLocationChangedEventArgs e)
    {
        if (_watchWanted)
        {
            var position = ToPoint(e.Location);
            MainThread.BeginInvokeOnMainThread(() => PositionChanged?.Invoke(this, position));
        }
    }

    // Android reports Restricted when only the approximate location was allowed, which is enough here.
    private static bool IsUsable(PermissionStatus status) =>
        status == PermissionStatus.Granted ||
        (status == PermissionStatus.Restricted && DeviceInfo.Current.Platform == DevicePlatform.Android);

    private static GeoPoint ToPoint(Location location) => new(location.Latitude, location.Longitude);
}
