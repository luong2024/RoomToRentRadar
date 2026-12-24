using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class PushNotificationService : IPushNotificationService, IDisposable
{
    internal const string DevicePushTokenStorageKey = "push_notification_device_token";
    internal const string PendingUnregisterTokenStorageKey = "push_notification_pending_unregister_token";
    internal const string PendingUnregisterUserIdStorageKey = "push_notification_pending_unregister_user_id";
    internal const string PendingNativeTokenDeleteStorageKey = "push_notification_pending_native_token_delete";
    internal static readonly TimeSpan DefaultNativeTokenOperationTimeout = TimeSpan.FromSeconds(10);

    private readonly INotificationPreferencesClient _preferencesClient;
    private readonly IPlatformNotificationPermissionService _permissionService;
    private readonly INativePushTokenProvider _tokenProvider;
    private readonly ISecureStorageService _secureStorage;
    private readonly IAuthSessionState _authSessionState;
    private readonly TimeSpan _nativeTokenOperationTimeout;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _stateLock = new();

    private long _lifecycleGeneration;
    private int _pendingLogoutCount;
    private CancellationTokenSource? _activeRegistrationCts;
    private (string Token, string? UserId)? _inFlightRegistrationAttempt;
    private bool _disposed;
    private string? _lastAuthenticatedUserId;

    public PushNotificationService(
        INotificationPreferencesClient preferencesClient,
        IPlatformNotificationPermissionService permissionService,
        INativePushTokenProvider tokenProvider,
        ISecureStorageService secureStorage,
        IAuthSessionState authSessionState,
        TimeSpan? nativeTokenOperationTimeout = null)
    {
        _preferencesClient = preferencesClient ?? throw new ArgumentNullException(nameof(preferencesClient));
        _permissionService = permissionService ?? throw new ArgumentNullException(nameof(permissionService));
        _tokenProvider = tokenProvider ?? throw new ArgumentNullException(nameof(tokenProvider));
        _secureStorage = secureStorage ?? throw new ArgumentNullException(nameof(secureStorage));
        _authSessionState = authSessionState ?? throw new ArgumentNullException(nameof(authSessionState));
        if (nativeTokenOperationTimeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(nativeTokenOperationTimeout),
                "Native token operation timeout must be positive.");
        }

        _nativeTokenOperationTimeout = nativeTokenOperationTimeout ?? DefaultNativeTokenOperationTimeout;
        _lastAuthenticatedUserId = GetCurrentUserId();
        _authSessionState.CurrentUserChanged += OnAuthSessionUserChanged;
    }

    public Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default) =>
        _permissionService.GetPermissionStatusAsync(cancellationToken);

    public async Task<NotificationPermissionStatus> EnsurePermissionAndRegisterAsync(
        CancellationToken cancellationToken = default)
    {
        // Keep OS permission prompts outside _lifecycleGate so a system dialog never blocks logout.
        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            permissionStatus = await _permissionService.RequestPermissionAsync(cancellationToken);
        }

        if (!_authSessionState.IsAuthenticated || permissionStatus != NotificationPermissionStatus.Granted)
        {
            return permissionStatus;
        }

        var callerSession = CaptureSessionSnapshot();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await RegisterFromProviderCoreAsync(callerSession, cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }

        return permissionStatus;
    }

    public async Task RegisterIfPermissionGrantedAsync(CancellationToken cancellationToken = default)
    {
        if (!_authSessionState.IsAuthenticated)
        {
            return;
        }

        var callerSession = CaptureSessionSnapshot();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await RegisterOrDeactivateOnPermissionCoreAsync(callerSession, cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task SyncRefreshedTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token) || !_authSessionState.IsAuthenticated)
        {
            return;
        }

        var callerSession = CaptureSessionSnapshot();
        var trimmedToken = token.Trim();
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await SyncRefreshedTokenCoreAsync(trimmedToken, callerSession, cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default)
    {
        var logoutCallerUserId = GetCurrentUserId();
        CancellationTokenSource? ctsToCancel;
        lock (_stateLock)
        {
            _lifecycleGeneration++;
            _pendingLogoutCount++;
            ctsToCancel = _activeRegistrationCts;
        }

        CancelQuietly(ctsToCancel);

        var gateAcquired = false;
        try
        {
            await _lifecycleGate.WaitAsync(cancellationToken);
            gateAcquired = true;
            await UnregisterCurrentDeviceCoreAsync(logoutCallerUserId, cancellationToken);
        }
        finally
        {
            lock (_stateLock)
            {
                _pendingLogoutCount = Math.Max(0, _pendingLogoutCount - 1);
            }

            if (gateAcquired)
            {
                _lifecycleGate.Release();
            }
        }
    }

    public async Task FlushPendingUnregisterAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await FlushPendingUnregisterCoreAsync(cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task ReconcilePendingLifecycleAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            await ReconcilePendingLifecycleCoreAsync(cancellationToken);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _authSessionState.CurrentUserChanged -= OnAuthSessionUserChanged;
        CancellationTokenSource? ctsToCancel;
        lock (_stateLock)
        {
            ctsToCancel = _activeRegistrationCts;
            _activeRegistrationCts = null;
        }

        CancelQuietly(ctsToCancel);
    }

    private async void OnAuthSessionUserChanged(object? sender, AuthUser? user)
    {
        CancellationTokenSource? ctsToCancel;
        string? previousUserId;
        lock (_stateLock)
        {
            previousUserId = _lastAuthenticatedUserId;
            _lastAuthenticatedUserId = user?.Id.ToString("D");
            _lifecycleGeneration++;
            ctsToCancel = _activeRegistrationCts;
        }

        CancelQuietly(ctsToCancel);

        if (user is not null || previousUserId is null)
        {
            return;
        }

        // Queue cleanup before a subsequent sign-in can register a new token.
        await _lifecycleGate.WaitAsync();
        try
        {
            var token = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
            if (!string.IsNullOrWhiteSpace(token))
            {
                // The expired session can no longer authorize a backend DELETE.
                await SavePendingUnregisterStateAsync(token, previousUserId);
                _secureStorage.Remove(DevicePushTokenStorageKey);
                await DeleteNativeTokenWithPendingFallbackCoreAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Push cleanup after session loss failed: {ex.GetType().Name}");
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task RegisterOrDeactivateOnPermissionCoreAsync(
        SessionSnapshot callerSession,
        CancellationToken cancellationToken)
    {
        if (!IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (!IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            if (permissionStatus == NotificationPermissionStatus.Denied)
            {
                await DeactivateStoredDeviceIfPermissionRevokedCoreAsync(cancellationToken);
            }

            return;
        }

        await RegisterFromProviderCoreAsync(callerSession, cancellationToken);
    }

    private async Task RegisterFromProviderCoreAsync(
        SessionSnapshot callerSession,
        CancellationToken cancellationToken)
    {
        if (!IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        var (_, isNativeDeleteClean) = await TryCompletePendingNativeTokenDeleteCoreAsync(cancellationToken);
        if (!isNativeDeleteClean || !IsSessionSnapshotValid(callerSession))
        {
            // Do not register a token while a pending native FCM deletion is still failing or after session changed.
            return;
        }

        // Only register genuine tokens issued by a native push provider (never register fake/simulated tokens).
        var tokenResult = await GetRegistrationTokenBoundedAsync(callerSession, cancellationToken);
        if (!IsSessionSnapshotValid(callerSession) ||
            !tokenResult.IsAvailable ||
            tokenResult.IsSimulated ||
            string.IsNullOrWhiteSpace(tokenResult.Token))
        {
            return;
        }

        var trimmedToken = tokenResult.Token.Trim();
        await FlushPendingUnregisterIfDifferentCoreAsync(trimmedToken, cancellationToken);
        await RegisterTokenCoreAsync(trimmedToken, callerSession, cancellationToken);
    }

    private async Task SyncRefreshedTokenCoreAsync(
        string refreshedToken,
        SessionSnapshot callerSession,
        CancellationToken cancellationToken)
    {
        if (!IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        var permissionStatus = await _permissionService.GetPermissionStatusAsync(cancellationToken);
        if (!IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        if (permissionStatus != NotificationPermissionStatus.Granted)
        {
            if (permissionStatus == NotificationPermissionStatus.Denied)
            {
                await DeactivateStoredDeviceIfPermissionRevokedCoreAsync(cancellationToken);
            }

            return;
        }

        var (hadPendingDelete, isNativeDeleteClean) = await TryCompletePendingNativeTokenDeleteCoreAsync(cancellationToken);
        if (!isNativeDeleteClean || !IsSessionSnapshotValid(callerSession))
        {
            return;
        }

        string tokenToRegister;
        if (hadPendingDelete)
        {
            // Pending native deletion just invalidated the previous native token; fetch a fresh post-delete token.
            var freshResult = await GetRegistrationTokenBoundedAsync(callerSession, cancellationToken);
            if (!IsSessionSnapshotValid(callerSession) ||
                !freshResult.IsAvailable ||
                freshResult.IsSimulated ||
                string.IsNullOrWhiteSpace(freshResult.Token))
            {
                return;
            }

            tokenToRegister = freshResult.Token.Trim();
        }
        else
        {
            tokenToRegister = refreshedToken;
        }

        await FlushPendingUnregisterIfDifferentCoreAsync(tokenToRegister, cancellationToken);
        await RegisterTokenCoreAsync(tokenToRegister, callerSession, cancellationToken);
    }

    private async Task RegisterTokenCoreAsync(
        string trimmedToken,
        SessionSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        CancellationTokenSource regCts;
        lock (_stateLock)
        {
            if (!IsSessionSnapshotValidUnlocked(snapshot))
            {
                return;
            }

            regCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _activeRegistrationCts = regCts;
            _inFlightRegistrationAttempt = (trimmedToken, snapshot.UserId);
        }

        var registrationCompleted = false;
        try
        {
            var expectedOwnershipVersion = await _preferencesClient.GetDeviceOwnershipVersionAsync(
                trimmedToken,
                regCts.Token);

            if (!IsSessionSnapshotValid(snapshot))
            {
                // Session changed or logout began before POST was issued; fall through to invalidation handling.
            }
            else if (expectedOwnershipVersion.HasValue)
            {
                await _preferencesClient.RegisterDeviceAsync(
                    trimmedToken,
                    _permissionService.CurrentPlatform,
                    _permissionService.DeviceDisplayName,
                    expectedOwnershipVersion,
                    regCts.Token);
                registrationCompleted = true;
            }
            else
            {
                await _preferencesClient.RegisterDeviceAsync(
                    trimmedToken,
                    _permissionService.CurrentPlatform,
                    _permissionService.DeviceDisplayName,
                    regCts.Token);
                registrationCompleted = true;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Registration was interrupted by logout or session change; hand off or compensate below.
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeRegistrationCts, regCts))
                {
                    _activeRegistrationCts = null;
                }
            }

            regCts.Dispose();
        }

        if (!IsSessionSnapshotValid(snapshot))
        {
            // Never persist DevicePushTokenStorageKey for a session that has logged out or changed.
            if (HasPendingLogoutWaiter())
            {
                // Leave _inFlightRegistrationAttempt for the waiting UnregisterCurrentDeviceAsync call
                // so it performs a single unified backend unregistration + native token deletion.
                return;
            }

            ClearInFlightRegistrationAttempt();
            await CompensateInvalidatedRegistrationCoreAsync(trimmedToken, snapshot.UserId);
            return;
        }

        if (!registrationCompleted)
        {
            ClearInFlightRegistrationAttempt();
            return;
        }

        ClearInFlightRegistrationAttempt();
        await _secureStorage.SetAsync(DevicePushTokenStorageKey, trimmedToken);

        // Clear pending unregister ONLY if it referred to this exact token (now atomically owned by current user)
        // or belonged to the current user. Never clear another account's unrotated pending token.
        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (!string.IsNullOrWhiteSpace(pendingToken) &&
            (string.Equals(pendingToken.Trim(), trimmedToken, StringComparison.Ordinal) ||
             await CanCurrentUserUnregisterPendingTokenCoreAsync()))
        {
            ClearPendingUnregisterState();
        }
    }

    private async Task CompensateInvalidatedRegistrationCoreAsync(string trimmedToken, string? originalUserId)
    {
        if (_authSessionState.IsAuthenticated &&
            (originalUserId is null || string.Equals(GetCurrentUserId(), originalUserId, StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                await _preferencesClient.UnregisterDeviceAsync(trimmedToken, CancellationToken.None);
            }
            catch
            {
                await SavePendingUnregisterStateAsync(trimmedToken, originalUserId);
            }
        }
        else
        {
            var currentStoredToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
            var anotherAccountOwnsToken = _authSessionState.IsAuthenticated &&
                string.Equals(currentStoredToken?.Trim(), trimmedToken, StringComparison.Ordinal);

            if (!anotherAccountOwnsToken)
            {
                await SavePendingUnregisterStateAsync(trimmedToken, originalUserId);
            }
        }

        if (!_authSessionState.IsAuthenticated)
        {
            await DeleteNativeTokenWithPendingFallbackCoreAsync();
        }
    }

    private async Task UnregisterCurrentDeviceCoreAsync(
        string? logoutCallerUserId,
        CancellationToken cancellationToken)
    {
        (string Token, string? UserId)? attempted;
        lock (_stateLock)
        {
            attempted = _inFlightRegistrationAttempt;
            _inFlightRegistrationAttempt = null;
        }

        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        var tokenToUnregister = !string.IsNullOrWhiteSpace(existingToken)
            ? existingToken
            : attempted?.Token;
        var effectiveUserId = logoutCallerUserId ?? attempted?.UserId ?? GetCurrentUserId();

        if (string.IsNullOrWhiteSpace(tokenToUnregister))
        {
            await FlushPendingUnregisterCoreAsync(cancellationToken);
            return;
        }

        var isDifferentAuthenticatedUser = _authSessionState.IsAuthenticated &&
            !string.IsNullOrWhiteSpace(effectiveUserId) &&
            !string.Equals(GetCurrentUserId(), effectiveUserId, StringComparison.OrdinalIgnoreCase);

        if (isDifferentAuthenticatedUser)
        {
            await SavePendingUnregisterStateAsync(tokenToUnregister, effectiveUserId);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            await DeleteNativeTokenWithPendingFallbackCoreAsync();
            return;
        }

        try
        {
            await _preferencesClient.UnregisterDeviceAsync(tokenToUnregister, cancellationToken);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            if (await CanUserUnregisterPendingTokenCoreAsync(effectiveUserId))
            {
                ClearPendingUnregisterState();
            }
        }
        catch
        {
            // Preserve both the token and the owning userId when offline during logout so another account
            // cannot falsely mark this user's registration as unregistered (P1).
            await SavePendingUnregisterStateAsync(tokenToUnregister, effectiveUserId);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            throw;
        }
        finally
        {
            // Always rotate/delete the native FCM token on logout (even if offline) so Google Play Services
            // stops delivering notifications for the signed-out account to this device.
            await DeleteNativeTokenWithPendingFallbackCoreAsync();
        }
    }

    private async Task FlushPendingUnregisterCoreAsync(CancellationToken cancellationToken)
    {
        await TryCompletePendingNativeTokenDeleteCoreAsync(cancellationToken);

        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (string.IsNullOrWhiteSpace(pendingToken) || !_authSessionState.IsAuthenticated)
        {
            return;
        }

        if (!await CanCurrentUserUnregisterPendingTokenCoreAsync())
        {
            // Do not call DELETE /devices under a different account's identity and do not clear
            // the previous account's pending state (P1).
            return;
        }

        await _preferencesClient.UnregisterDeviceAsync(pendingToken, cancellationToken);
        ClearPendingUnregisterState();
    }

    private async Task ReconcilePendingLifecycleCoreAsync(CancellationToken cancellationToken)
    {
        var (hadPendingDelete, isNativeDeleteClean) = await TryCompletePendingNativeTokenDeleteCoreAsync(cancellationToken);

        if (!_authSessionState.IsAuthenticated)
        {
            return;
        }

        await TryFlushPendingUnregisterCoreQuietlyAsync(cancellationToken);

        if (!isNativeDeleteClean)
        {
            return;
        }

        // If a pending native deletion just succeeded in an authenticated session (or no active token is stored yet),
        // re-register a fresh native token with the backend when permission is granted.
        var storedToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (hadPendingDelete || string.IsNullOrWhiteSpace(storedToken))
        {
            var currentSnapshot = CaptureSessionSnapshot();
            if (!currentSnapshot.IsAuthenticated)
            {
                return;
            }

            await RegisterOrDeactivateOnPermissionCoreAsync(currentSnapshot, cancellationToken);
        }
    }

    private async Task FlushPendingUnregisterIfDifferentCoreAsync(string activeToken, CancellationToken cancellationToken)
    {
        var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
        if (string.IsNullOrWhiteSpace(pendingToken))
        {
            return;
        }

        if (string.Equals(pendingToken.Trim(), activeToken, StringComparison.Ordinal))
        {
            // Keep pending state until RegisterTokenCoreAsync succeeds and atomically claims ownership server-side.
            return;
        }

        if (!await CanCurrentUserUnregisterPendingTokenCoreAsync())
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

    private async Task<(bool HadPendingDelete, bool IsClean)> TryCompletePendingNativeTokenDeleteCoreAsync(
        CancellationToken cancellationToken)
    {
        var pendingDelete = await _secureStorage.GetAsync(PendingNativeTokenDeleteStorageKey);
        if (string.IsNullOrWhiteSpace(pendingDelete))
        {
            return (HadPendingDelete: false, IsClean: true);
        }

        try
        {
            await DeleteRegistrationTokenBoundedAsync(cancellationToken);
            _secureStorage.Remove(PendingNativeTokenDeleteStorageKey);

            // If a local device token was stored prior to this native deletion, it is now dead in Firebase;
            // clear it and queue backend cleanup if no other pending unregister is recorded.
            var staleStoredToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
            if (!string.IsNullOrWhiteSpace(staleStoredToken))
            {
                _secureStorage.Remove(DevicePushTokenStorageKey);
                var existingPending = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
                if (string.IsNullOrWhiteSpace(existingPending) && _authSessionState.IsAuthenticated)
                {
                    await SavePendingUnregisterStateAsync(staleStoredToken, GetCurrentUserId());
                }
            }

            return (HadPendingDelete: true, IsClean: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Keep flag for next retry; do not allow doomed token registration while native delete is failing.
            return (HadPendingDelete: true, IsClean: false);
        }
    }

    private async Task DeleteNativeTokenWithPendingFallbackCoreAsync()
    {
        try
        {
            await DeleteRegistrationTokenBoundedAsync(CancellationToken.None);
            _secureStorage.Remove(PendingNativeTokenDeleteStorageKey);
        }
        catch
        {
            // Record failure or timeout so the next startup/login retries native token rotation before registering.
            await _secureStorage.SetAsync(PendingNativeTokenDeleteStorageKey, "1");
        }
    }

    private async Task<PushTokenResult> GetRegistrationTokenBoundedAsync(
        SessionSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        CancellationTokenSource regCts;
        lock (_stateLock)
        {
            if (!IsSessionSnapshotValidUnlocked(snapshot))
            {
                return PushTokenResult.Unavailable();
            }

            regCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            regCts.CancelAfter(_nativeTokenOperationTimeout);
            _activeRegistrationCts = regCts;
        }

        try
        {
            var tokenResult = await _tokenProvider
                .GetRegistrationTokenAsync(regCts.Token)
                .WaitAsync(regCts.Token);

            return IsSessionSnapshotValid(snapshot)
                ? tokenResult
                : PushTokenResult.Unavailable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return PushTokenResult.Unavailable();
        }
        finally
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeRegistrationCts, regCts))
                {
                    _activeRegistrationCts = null;
                }
            }

            regCts.Dispose();
        }
    }

    private async Task DeleteRegistrationTokenBoundedAsync(CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_nativeTokenOperationTimeout);
        await _tokenProvider
            .DeleteRegistrationTokenAsync(timeoutCts.Token)
            .WaitAsync(timeoutCts.Token);
    }

    private async Task DeactivateStoredDeviceIfPermissionRevokedCoreAsync(CancellationToken cancellationToken)
    {
        var existingToken = await _secureStorage.GetAsync(DevicePushTokenStorageKey);
        if (string.IsNullOrWhiteSpace(existingToken))
        {
            await TryFlushPendingUnregisterCoreQuietlyAsync(cancellationToken);
            return;
        }

        var currentUserId = GetCurrentUserId();
        try
        {
            await _preferencesClient.UnregisterDeviceAsync(existingToken, cancellationToken);
            _secureStorage.Remove(DevicePushTokenStorageKey);
            if (await CanCurrentUserUnregisterPendingTokenCoreAsync())
            {
                ClearPendingUnregisterState();
            }
        }
        catch
        {
            // Persist pending unregister state owned by the current user so offline revocation
            // is reconciled once connectivity returns, without crashing background token/message callbacks.
            await SavePendingUnregisterStateAsync(existingToken, currentUserId);
            _secureStorage.Remove(DevicePushTokenStorageKey);
        }
    }

    private async Task TryFlushPendingUnregisterCoreQuietlyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var pendingToken = await _secureStorage.GetAsync(PendingUnregisterTokenStorageKey);
            if (string.IsNullOrWhiteSpace(pendingToken) || !_authSessionState.IsAuthenticated)
            {
                return;
            }

            if (!await CanCurrentUserUnregisterPendingTokenCoreAsync())
            {
                return;
            }

            await _preferencesClient.UnregisterDeviceAsync(pendingToken, cancellationToken);
            ClearPendingUnregisterState();
        }
        catch
        {
            // Keep pending token for a subsequent retry when network returns.
        }
    }

    private Task<bool> CanCurrentUserUnregisterPendingTokenCoreAsync() =>
        CanUserUnregisterPendingTokenCoreAsync(GetCurrentUserId());

    private async Task<bool> CanUserUnregisterPendingTokenCoreAsync(string? candidateUserId)
    {
        var pendingUserId = await _secureStorage.GetAsync(PendingUnregisterUserIdStorageKey);
        if (string.IsNullOrWhiteSpace(pendingUserId))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(candidateUserId) &&
               string.Equals(pendingUserId.Trim(), candidateUserId, StringComparison.OrdinalIgnoreCase);
    }

    private async Task SavePendingUnregisterStateAsync(string token, string? ownerUserId)
    {
        await _secureStorage.SetAsync(PendingUnregisterTokenStorageKey, token);
        if (!string.IsNullOrWhiteSpace(ownerUserId))
        {
            await _secureStorage.SetAsync(PendingUnregisterUserIdStorageKey, ownerUserId);
        }
        else
        {
            _secureStorage.Remove(PendingUnregisterUserIdStorageKey);
        }
    }

    private void ClearPendingUnregisterState()
    {
        _secureStorage.Remove(PendingUnregisterTokenStorageKey);
        _secureStorage.Remove(PendingUnregisterUserIdStorageKey);
    }

    private SessionSnapshot CaptureSessionSnapshot()
    {
        lock (_stateLock)
        {
            return new SessionSnapshot(
                IsAuthenticated: _authSessionState.IsAuthenticated,
                UserId: GetCurrentUserId(),
                SessionEpoch: _authSessionState.SessionEpoch,
                LifecycleGeneration: _lifecycleGeneration);
        }
    }

    private bool IsSessionSnapshotValid(SessionSnapshot snapshot)
    {
        lock (_stateLock)
        {
            return IsSessionSnapshotValidUnlocked(snapshot);
        }
    }

    private bool IsSessionSnapshotValidUnlocked(SessionSnapshot snapshot)
    {
        if (!snapshot.IsAuthenticated || !_authSessionState.IsAuthenticated)
        {
            return false;
        }

        if (_lifecycleGeneration != snapshot.LifecycleGeneration)
        {
            return false;
        }

        if (_authSessionState.SessionEpoch != snapshot.SessionEpoch)
        {
            return false;
        }

        var currentUserId = GetCurrentUserId();
        return string.Equals(currentUserId, snapshot.UserId, StringComparison.OrdinalIgnoreCase);
    }

    private bool HasPendingLogoutWaiter()
    {
        lock (_stateLock)
        {
            return _pendingLogoutCount > 0;
        }
    }

    private void ClearInFlightRegistrationAttempt()
    {
        lock (_stateLock)
        {
            _inFlightRegistrationAttempt = null;
        }
    }

    private string? GetCurrentUserId() =>
        _authSessionState.CurrentUser is { } user && user.Id != Guid.Empty
            ? user.Id.ToString("D")
            : null;

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Registration already completed and disposed its CTS.
        }
    }

    private readonly record struct SessionSnapshot(
        bool IsAuthenticated,
        string? UserId,
        long SessionEpoch,
        long LifecycleGeneration);
}
