using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Platform abstraction (OCP/LSP) for checking and requesting OS push-notification permission.
/// Must always return a valid <see cref="NotificationPermissionStatus"/> and never throw NotSupportedException.
/// </summary>
public interface IPlatformNotificationPermissionService
{
    PushPlatformModel CurrentPlatform { get; }

    string DeviceDisplayName { get; }

    Task<NotificationPermissionStatus> GetPermissionStatusAsync(CancellationToken cancellationToken = default);

    Task<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default);
}
