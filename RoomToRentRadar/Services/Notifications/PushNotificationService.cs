using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class PushNotificationService : IPushNotificationService
{
    internal const string DevicePushTokenStorageKey = "push_notification_device_token";
    internal const string PendingUnregisterTokenStorageKey = "push_notification_pending_unregister_token";
    internal const string PendingUnregisterUserIdStorageKey = "push_notification_pending_unregister_user_id";
    internal const string PendingNativeTokenDeleteStorageKey = "push_notification_pending_native_token_delete";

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

        await RetryPendingNativeTokenDeleteIfNeededAsync(cancellationToken);

        // Only register genuine tokens issued by a native push provider (never register fake/simulated tokens).
        var tokenResult = await _tokenProvider.GetRegistrationTokenAsync(cancellationToken);
        if (!tokenResult.IsAvailable || tokenResult.IsSimulated || string.IsNullOrWhiteSpace(tokenResult.Token))
        {
            return permissionStatus;
        }

        var trimmedToken = tokenResult.Token.Trim();
        await FlushPendingUnregisterIfDifferentAsync(trimmedToken, cancellationToken);
        await RegisterTokenAsync(trimmedToken, cancellationToken);

        return permissionStatus;
    }

    public async Task RegisterIfPermissionGrantedAsync(CancellationToken cancellationToken = default)
    {
        if (!_authSessionState.IsAuthenticated)
        {
            return;
        }

        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            if (permissionStatus == NotificationPermissionStatus.Denied)
            {
                await DeactivateStoredDeviceIfPermissionRevokedAsync(cancellationToken);
            }

            return;
        }

        await RetryPendingNativeTokenDeleteIfNeededAsync(cancellationToken);

        var tokenResult = await _tokenProvider.GetRegistrationTokenAsync(cancellationToken);
        if (!tokenResult.IsAvailable || tokenResult.IsSimulated || string.IsNullOrWhiteSpace(tokenResult.Token))
        {
            return;
        }

        var trimmedToken = tokenResult.Token.Trim();
        await FlushPendingUnregisterIfDifferentAsync(trimmedToken, cancellationToken);
        await RegisterTokenAsync(trimmedToken, cancellationToken);
    }

    public async Task SyncRefreshedTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || !_authSessionState.IsAuthenticated)
        {
            return;
        }

        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            if (permissionStatus == NotificationPermissionStatus.Denied)
            {
                await DeactivateStoredDeviceIfPermissionRevokedAsync(cancellationToken);
            }

            return;
        }

        var trimmedToken = token.Trim();
        await FlushPendingUnregisterIfDifferentAsync(trimmedToken, cancellationToken);
        await RegisterTokenAsync(trimmedToken, cancellationToken);
    }

    public async Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default)
    {
        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        var currentUserId = GetCurrentUserId();

        if (string.IsNullOrWhiteSpace(existingToken))
        {
            await FlushPendingUnregisterAsync(cancellationToken);
            return;
        }

        try
        {
            await _preferencesClient.UnregisterDeviceAsync(existingToken, cancellationToken);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            ClearPendingUnregisterState();
        }
        catch
        {
            // Preserve both the token and the owning userId when offline during logout so another account
            // cannot falsely mark this user's registration as unregistered (P1).
            await _secureStorage.SetAsync(PendingUnregisterTokenStorageKey, existingToken);
            if (!string.IsNullOrWhiteSpace(currentUserId))
            {
                await _secureStorage.SetAsync(PendingUnregisterUserIdStorageKey, currentUserId);
            }
            else
            {
                _secureStorage.Remove(PendingUnregisterUserIdStorageKey);
            }

            _secureStorage.Remove(DevicePushTokenStorageKey);
            throw;
        }
        finally
        {
            // Always rotate/delete the native FCM token on logout (even if offline) so Google Play Services
            // stops delivering notifications for the signed-out account to this device.
            try
            {
                await _tokenProvider.DeleteRegistrationTokenAsync(CancellationToken.None);
                _secureStorage.Remove(PendingNativeTokenDeleteStorageKey);
            }
            catch
            {
                // Record failure so the next login/startup retries native token rotation before registering.
                await _secureStorage.SetAsync(PendingNativeTokenDeleteStorageKey, "1");
            }
        }
    }

    public async Task FlushPendingUnregisterAsync(CancellationToken cancellationToken = default)
    {
        await RetryPendingNativeTokenDeleteIfNeededAsync(cancellationToken);

        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (string.IsNullOrWhiteSpace(pendingToken) || !_authSessionState.IsAuthenticated)
        {
            return;
        }

        if (!await CanCurrentUserUnregisterPendingTokenAsync())
        {
            // Do not call DELETE /devices under a different account's identity and do not clear
            // the previous account's pending state (P1).
            return;
        }

        await _preferencesClient.UnregisterDeviceAsync(pendingToken, cancellationToken);
        ClearPendingUnregisterState();
    }

    public async Task ReconcilePendingLifecycleAsync(CancellationToken cancellationToken = default)
    {
        await RetryPendingNativeTokenDeleteIfNeededAsync(cancellationToken);

        if (_authSessionState.IsAuthenticated)
        {
            await TryFlushPendingUnregisterQuietlyAsync(cancellationToken);
        }
    }

    private async Task FlushPendingUnregisterIfDifferentAsync(string activeToken, CancellationToken cancellationToken)
    {
        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (string.IsNullOrWhiteSpace(pendingToken))
        {
            return;
        }

        if (string.Equals(pendingToken.Trim(), activeToken, StringComparison.Ordinal))
        {
            // Keep pending state until RegisterTokenAsync succeeds and atomically claims ownership server-side.
            return;
        }

        if (!await CanCurrentUserUnregisterPendingTokenAsync())
        {
            // Pending token belongs to a different signed-out account; do not issue a no-op DELETE as the new user
            // and do not discard the pending token.
            return;
        }

        try
        {
            await _preferencesClient.UnregisterDeviceAsync(pendingToken, cancellationToken);
            ClearPendingUnregisterState();
        }
        catch
        {
            // Keep pending token for a subsequent retry.
        }
    }

    private async Task RegisterTokenAsync(string trimmedToken, CancellationToken cancellationToken)
    {
        await _preferencesClient.RegisterDeviceAsync(
            trimmedToken,
            _permissionService.CurrentPlatform,
            _permissionService.DeviceDisplayName,
            cancellationToken);
        await _secureStorage.SetAsync(DevicePushTokenStorageKey, trimmedToken);

        // Clear pending unregister ONLY if it referred to this exact token (now atomically owned by current user)
        // or belonged to the current user. Never clear another account's unrotated pending token.
        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (!string.IsNullOrWhiteSpace(pendingToken) &&
            (string.Equals(pendingToken.Trim(), trimmedToken, StringComparison.Ordinal) ||
             await CanCurrentUserUnregisterPendingTokenAsync()))
        {
            ClearPendingUnregisterState();
        }
    }

    private async Task RetryPendingNativeTokenDeleteIfNeededAsync(CancellationToken cancellationToken)
    {
        var pendingDelete = await _secureStorage.GetAsync(PendingNativeTokenDeleteStorageKey);
        if (string.IsNullOrWhiteSpace(pendingDelete))
        {
            return;
        }

        try
        {
            await _tokenProvider.DeleteRegistrationTokenAsync(cancellationToken);
            _secureStorage.Remove(PendingNativeTokenDeleteStorageKey);
        }
        catch
        {
            // Keep flag for next retry; atomic server-side ownership claim still prevents cross-account push if token is reused.
        }
    }

    private async Task<bool> CanCurrentUserUnregisterPendingTokenAsync()
    {
        var pendingUserId = await _secureStorage.GetAsync(PendingUnregisterUserIdStorageKey);
        if (string.IsNullOrWhiteSpace(pendingUserId))
        {
            return true;
        }

        var currentUserId = GetCurrentUserId();
        return !string.IsNullOrWhiteSpace(currentUserId) &&
               string.Equals(pendingUserId.Trim(), currentUserId, StringComparison.OrdinalIgnoreCase);
    }

    private string? GetCurrentUserId() =>
        _authSessionState.CurrentUser is { } user && user.Id != Guid.Empty
            ? user.Id.ToString("D")
            : null;

    private async Task DeactivateStoredDeviceIfPermissionRevokedAsync(CancellationToken cancellationToken)
    {
        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (string.IsNullOrWhiteSpace(existingToken))
        {
            await TryFlushPendingUnregisterQuietlyAsync(cancellationToken);
            return;
        }

        var currentUserId = GetCurrentUserId();
        try
        {
            await _preferencesClient.UnregisterDeviceAsync(existingToken, cancellationToken);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            if (await CanCurrentUserUnregisterPendingTokenAsync())
            {
                ClearPendingUnregisterState();
            }
        }
        catch
        {
            // Persist pending unregister state owned by the current user so offline revocation
            // is reconciled once connectivity returns, without crashing background token/message callbacks.
            await _secureStorage.SetAsync(PendingUnregisterTokenStorageKey, existingToken);
            if (!string.IsNullOrWhiteSpace(currentUserId))
            {
                await _secureStorage.SetAsync(PendingUnregisterUserIdStorageKey, currentUserId);
            }
            else
            {
                _secureStorage.Remove(PendingUnregisterUserIdStorageKey);
            }

            _secureStorage.Remove(DevicePushTokenStorageKey);
        }
    }

    private async Task TryFlushPendingUnregisterQuietlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await FlushPendingUnregisterAsync(cancellationToken);
        }
        catch
        {
            // Keep pending token for a subsequent retry when network returns.
        }
    }

    private void ClearPendingUnregisterState()
    {
        _secureStorage.Remove(PendingUnregisterTokenStorageKey);
        _secureStorage.Remove(PendingUnregisterUserIdStorageKey);
    }
}
