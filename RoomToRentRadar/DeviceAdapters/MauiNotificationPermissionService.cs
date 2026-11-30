using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// <see cref="INotificationPermissionService"/> backed by MAUI <see cref="Permissions.PostNotifications"/> on Android 13+
/// (UC-07 A2, ADR-010, BR-ALR-06).
/// </summary>
public sealed class MauiNotificationPermissionService : INotificationPermissionService
{
    private readonly ILogger<MauiNotificationPermissionService> _logger;

    public MauiNotificationPermissionService(ILogger<MauiNotificationPermissionService> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

#if ANDROID
    public Task<bool> IsGrantedAsync() => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return true;
        }

        return await Permissions.CheckStatusAsync<Permissions.PostNotifications>() == PermissionStatus.Granted;
    });

    public Task<bool> RequestAsync() => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            return true;
        }

        try
        {
            if (await Permissions.CheckStatusAsync<Permissions.PostNotifications>() == PermissionStatus.Granted)
            {
                return true;
            }

            return await Permissions.RequestAsync<Permissions.PostNotifications>() == PermissionStatus.Granted;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "The notification permission could not be requested.");
            return false;
        }
    });
#else
    public Task<bool> IsGrantedAsync() => Task.FromResult(true);

    public Task<bool> RequestAsync() => Task.FromResult(true);
#endif
}
