using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Coordinates mobile push-notification permission and native device token lifecycle (SRP/ISP).
/// </summary>
public interface IPushNotificationService
{
    Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default);

    Task<NotificationPermissionStatus> EnsurePermissionAndRegisterAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Silently registers the device token when notification permission has already been granted
    /// (e.g., immediately upon account switch / sign-in without prompting the user).
    /// </summary>
    Task RegisterIfPermissionGrantedAsync(CancellationToken cancellationToken = default);

    Task SyncRefreshedTokenAsync(string token, CancellationToken cancellationToken = default);

    Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default);

    Task FlushPendingUnregisterAsync(CancellationToken cancellationToken = default);

    Task ReconcilePendingLifecycleAsync(CancellationToken cancellationToken = default) =>
        FlushPendingUnregisterAsync(cancellationToken);
}
