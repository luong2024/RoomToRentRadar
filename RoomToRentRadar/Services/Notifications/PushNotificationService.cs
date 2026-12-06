using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class PushNotificationService : IPushNotificationService
{
    private const string DevicePushTokenStorageKey = "push_notification_device_token";

    private readonly INotificationPreferencesClient _preferencesClient;
    private readonly IPlatformNotificationPermissionService _permissionService;
    private readonly INativePushTokenProvider _tokenProvider;
    private readonly ISecureStorageService _secureStorage;
    private readonly IAuthSessionState _authSessionState;

    public PushNotificationService(
        INotificationPreferencesClient preferencesClient,
        IPlatformNotificationPermissionService permissionService,
        INativePushTokenProvider tokenProvider,
        ISecureStorageService secureStorage,
        IAuthSessionState authSessionState)
    {
        _preferencesClient = preferencesClient ?? throw new ArgumentNullException(nameof(preferencesClient));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
        _authSessionState = authSessionState ?? throw new ArgumentNullException(nameof(authSessionState));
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

        if (!_authSessionState.IsAuthenticated || permissionStatus != NotificationPermissionStatus.Granted)
        {
            return permissionStatus;
        }

        // Only register genuine tokens issued by a native push provider (never register fake/simulated tokens).
        var tokenResult = await _tokenProvider.GetRegistrationTokenAsync(cancellationToken);
        if (!tokenResult.IsAvailable || tokenResult.IsSimulated || string.IsNullOrWhiteSpace(tokenResult.Token))
        {
            return permissionStatus;
        }

        var trimmedToken = tokenResult.Token.Trim();
        await _preferencesClient.RegisterDeviceAsync(
            trimmedToken,
            _permissionService.CurrentPlatform,
            _permissionService.DeviceDisplayName,
            cancellationToken);
        await _secureStorage.SetAsync(DevicePushTokenStorageKey, trimmedToken);

        return permissionStatus;
    }

    public async Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default)
    {
        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (string.IsNullOrWhiteSpace(existingToken))
        {
            return;
        }

        try
        {
            await _preferencesClient.UnregisterDeviceAsync(existingToken, cancellationToken);
        }
        finally
        {
            _secureStorage.Remove(DevicePushTokenStorageKey);
        }
    }
}
