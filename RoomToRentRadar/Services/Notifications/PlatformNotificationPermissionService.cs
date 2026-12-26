using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class PlatformNotificationPermissionService : IPlatformNotificationPermissionService
{
    public PushPlatformModel CurrentPlatform
    {
        get
        {
#if ANDROID
            return PushPlatformModel.Android;
#elif IOS || MACCATALYST
            return PushPlatformModel.iOS;
#elif WINDOWS
            return PushPlatformModel.Windows;
#else
            return PushPlatformModel.Android;
#endif
        }
    }

    public string DeviceDisplayName
    {
        get
        {
            try
            {
                var name = $"{DeviceInfo.Current.Manufacturer} {DeviceInfo.Current.Model}".Trim();
                return string.IsNullOrWhiteSpace(name) ? DeviceInfo.Current.Platform.ToString() : name;
            }
            catch
            {
                return CurrentPlatform.ToString();
            }
        }
    }

    public Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default)
    {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var context = Android.App.Application.Context;
            var granted = AndroidX.Core.Content.ContextCompat.CheckSelfPermission(
                context,
                Android.Manifest.Permission.PostNotifications) == Android.Content.PM.Permission.Granted;
            return Task.FromResult(granted ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Denied);
        }

        return Task.FromResult(NotificationPermissionStatus.Granted);
#elif WINDOWS
        return Task.FromResult(NotificationPermissionStatus.Granted);
#else
        return Task.FromResult(NotificationPermissionStatus.Unsupported);
#endif
    }

    public async Task<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            var status = await MainThread.InvokeOnMainThreadAsync(async () =>
                await Permissions.RequestAsync<Permissions.PostNotifications>());
            return status == PermissionStatus.Granted
                ? NotificationPermissionStatus.Granted
                : NotificationPermissionStatus.Denied;
        }

        return NotificationPermissionStatus.Granted;
#else
        return await GetPermissionStatusAsync(cancellationToken);
#endif
    }
}
