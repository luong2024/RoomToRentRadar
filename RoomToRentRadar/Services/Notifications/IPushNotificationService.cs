using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Coordinates mobile push-notification permission, device token registration, and alert deep-linking.
/// </summary>
public interface IPushNotificationService
{
    Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default);

    Task<NotificationPermissionStatus> EnsurePermissionAndRegisterAsync(CancellationToken cancellationToken = default);

    Task UnregisterCurrentDeviceAsync(CancellationToken cancellationToken = default);

    Task OpenRoomFromAlertAsync(string roomId, CancellationToken cancellationToken = default);
}
