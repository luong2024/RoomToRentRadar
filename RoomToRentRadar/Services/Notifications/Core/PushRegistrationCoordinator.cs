using System.Diagnostics;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

public sealed class PushRegistrationCoordinator : IPushRegistrationCoordinator
{
    public const string PushEnabledPreferenceKey = "PushNotificationsEnabled";

    private readonly INotificationGateway _notificationGateway;
    private readonly IPushTokenProvider _pushTokenProvider;
    private readonly ISessionStore _sessionStore;
    private readonly IPreferencesStore _preferencesStore;
    private readonly INotificationPermissionService? _permissionService;

    public PushRegistrationCoordinator(
        INotificationGateway notificationGateway,
        IPushTokenProvider pushTokenProvider,
        ISessionStore sessionStore,
        IPreferencesStore preferencesStore,
        INotificationPermissionService? permissionService = null)
    {
        _notificationGateway = notificationGateway ?? throw new ArgumentNullException(nameof(notificationGateway));
        _pushTokenProvider = pushTokenProvider ?? throw new ArgumentNullException(nameof(pushTokenProvider));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _preferencesStore = preferencesStore ?? throw new ArgumentNullException(nameof(preferencesStore));
        _permissionService = permissionService;

        _ = new WeakTokenRefreshSubscription(this, _pushTokenProvider);
    }

    public bool IsPushEnabled
    {
        get
        {
            var raw = _preferencesStore.GetString(PushEnabledPreferenceKey);
            return !string.Equals(raw, bool.FalseString, StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool LastPermissionDenied { get; private set; }

    public async Task SyncOnSignedInAsync(CancellationToken ct = default)
    {
        if (!IsPushEnabled)
        {
            return;
        }

        if (!await _sessionStore.HasValidTokenAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var token = await _pushTokenProvider.GetTokenAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token))
            {
                return;
            }

            await RegisterTokenAsync(token.Trim(), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Push device sync failed: {0}", ex.GetType().Name);
        }
    }

    public async Task<bool> SetPushEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        _preferencesStore.SetString(PushEnabledPreferenceKey, enabled ? "true" : "false");

        if (enabled)
        {
            LastPermissionDenied = false;
            if (_permissionService is not null && !await _permissionService.IsGrantedAsync().ConfigureAwait(false))
            {
                // UC-07 A2 / ADR-010: prompt OS permission when enabling push; keep inbox active even if denied.
                var granted = await _permissionService.RequestAsync().ConfigureAwait(false);
                LastPermissionDenied = !granted;
            }

            await SyncOnSignedInAsync(ct).ConfigureAwait(false);
            return true;
        }

        LastPermissionDenied = false;
        await UnregisterBestEffortAsync(ct).ConfigureAwait(false);
        return false;
    }

    public async Task UnregisterOnSignOutAsync(CancellationToken ct = default)
    {
        await UnregisterBestEffortAsync(ct).ConfigureAwait(false);
    }

    private async Task RegisterTokenAsync(string pushToken, CancellationToken ct)
    {
        var installationId = _pushTokenProvider.GetOrCreateInstallationId();
        var request = new RegisterDeviceRequest(pushToken, _pushTokenProvider.Platform);
        await _notificationGateway.RegisterDeviceAsync(installationId, request, ct).ConfigureAwait(false);
    }

    private async Task UnregisterBestEffortAsync(CancellationToken ct)
    {
        if (!await _sessionStore.HasValidTokenAsync(ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            var installationId = _pushTokenProvider.GetOrCreateInstallationId();
            await _notificationGateway.UnregisterDeviceAsync(installationId, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Push device unregister failed: {0}", ex.GetType().Name);
        }
    }

    private async Task OnTokenRefreshedAsync(string newToken)
    {
        if (string.IsNullOrWhiteSpace(newToken) || !IsPushEnabled)
        {
            return;
        }

        try
        {
            if (await _sessionStore.HasValidTokenAsync().ConfigureAwait(false))
            {
                await RegisterTokenAsync(newToken.Trim(), CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Push token refresh sync failed: {0}", ex.GetType().Name);
        }
    }

    private sealed class WeakTokenRefreshSubscription
    {
        private readonly WeakReference<PushRegistrationCoordinator> _target;
        private readonly IPushTokenProvider _provider;

        public WeakTokenRefreshSubscription(PushRegistrationCoordinator target, IPushTokenProvider provider)
        {
            _target = new WeakReference<PushRegistrationCoordinator>(target);
            _provider = provider;
            _provider.TokenRefreshed += OnTokenRefreshed;
        }

        private void OnTokenRefreshed(object? sender, string token)
        {
            if (_target.TryGetTarget(out var target))
            {
                _ = target.OnTokenRefreshedAsync(token);
            }
            else
            {
                _provider.TokenRefreshed -= OnTokenRefreshed;
            }
        }
    }
}
