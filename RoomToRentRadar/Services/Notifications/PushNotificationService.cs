using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class PushNotificationService : IPushNotificationService
{
    private const string DevicePushTokenStorageKey = "push_notification_device_token";

    private readonly INotificationPreferencesClient _preferencesClient;
    private readonly IPlatformNotificationPermissionService _permissionService;
    private readonly ISecureStorageService _secureStorage;
    private readonly IAuthSessionState _authSessionState;
    private readonly INavigationService _navigationService;

    public PushNotificationService(
        INotificationPreferencesClient preferencesClient,
        IPlatformNotificationPermissionService permissionService,
        ISecureStorageService secureStorage,
        IAuthSessionState authSessionState,
        INavigationService navigationService)
    {
        _preferencesClient = preferencesClient ?? throw new ArgumentNullException(nameof(preferencesClient));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
        _authSessionState = authSessionState ?? throw new ArgumentNullException(nameof(authSessionState));
        _navigationService = navigationService ?? throw new ArgumentNullException(nameof(navigationService));
    }

    public Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default) =>
        _permissionService.GetPermissionStatusAsync(cancellationToken);

    public async Task<NotificationPermissionStatus> EnsurePermissionAndRegisterAsync(
        CancellationToken cancellationToken = default)
    {
        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            permissionStatus = await _permissionService.RequestPermissionAsync(cancellationToken);
        }

        if (!_authSessionState.IsAuthenticated)
        {
            return permissionStatus;
        }

        if (permissionStatus is NotificationPermissionStatus.Granted or NotificationPermissionStatus.Unsupported)
        {
            var token = await GetOrCreateDeviceTokenAsync();
            await _preferencesClient.RegisterDeviceAsync(
                token,
                _permissionService.CurrentPlatform,
                _permissionService.DeviceDisplayName,
                cancellationToken);
        }

        return permissionStatus;
    }

    public async Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default)
    {
        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (string.IsNullOrWhiteSpace(existingToken))
        {
            return;
        }

        await _preferencesClient.UnregisterDeviceAsync(existingToken, cancellationToken);
    }

    public Task OpenRoomFromAlertAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return Task.CompletedTask;
        }

        var parameters = new Dictionary<string, object>
        {
            ["roomId"] = roomId.Trim()
        };

        return _navigationService.GoToAsync(AppRoutes.RoomDetail, parameters);
    }

    private async Task<string> GetOrCreateDeviceTokenAsync()
    {
        var existing = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            return existing;
        }

        // Deterministic per-install device token ready to be replaced by a native FCM/APNs token once provisioned.
        var generated = $"rtr-{_permissionService.CurrentPlatform.ToString().ToLowerInvariant()}-{Guid.NewGuid():N}";
        await _secureStorage.SetAsync(DevicePushTokenStorageKey, generated);
        return generated;
    }
}
