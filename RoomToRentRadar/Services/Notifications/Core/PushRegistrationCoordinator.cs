using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Services.Search.Core;

namespace RoomToRentRadar.Services.Notifications.Core;

public sealed class PushRegistrationCoordinator : IPushRegistrationCoordinator
{
    public const string PushEnabledPreferenceKey = "PushNotificationsEnabled";

    public PushRegistrationCoordinator(
        INotificationGateway notificationGateway,
        IPushTokenProvider pushTokenProvider,
        ISessionStore sessionStore,
        IPreferencesStore preferencesStore,
        INotificationPermissionService? permissionService = null)
    {
        ArgumentNullException.ThrowIfNull(notificationGateway);
        ArgumentNullException.ThrowIfNull(pushTokenProvider);
        ArgumentNullException.ThrowIfNull(sessionStore);
        ArgumentNullException.ThrowIfNull(preferencesStore);
    }

    public bool IsPushEnabled => true;

    public Task SyncOnSignedInAsync(CancellationToken ct = default) => Task.CompletedTask;

    public Task<bool> SetPushEnabledAsync(bool enabled, CancellationToken ct = default) => Task.FromResult(enabled);

    public Task UnregisterOnSignOutAsync(CancellationToken ct = default) => Task.CompletedTask;
}
