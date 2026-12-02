using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Notifications;

/// <summary>
/// Safe no-op push notifier until T07.2 wires FCM delivery.
/// </summary>
public sealed class NullPushNotificationAdapter : IPushNotificationPort
{
    public Task NotifyNewMessageAsync(
        string recipientUserId,
        string senderDisplayName,
        string conversationId,
        string messagePreview,
        CancellationToken ct = default) =>
        Task.CompletedTask;
}
