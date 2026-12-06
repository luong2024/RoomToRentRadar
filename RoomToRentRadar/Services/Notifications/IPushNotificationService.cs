using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Coordinates mobile push-notification permission and native device token registration (SRP/ISP).
/// </summary>
public interface IPushNotificationService
{
    Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default);

    Task<NotificationPermissionStatus> EnsurePermissionAndRegisterAsync(CancellationToken cancellationToken = default);

    Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default);
}
