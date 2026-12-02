namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Delivers offline push notifications (ADR-009, ADR-010; implemented by FCM in T07.2).
/// </summary>
public interface IPushNotificationPort
{
    Task NotifyNewMessageAsync(
        string recipientUserId,
        string senderDisplayName,
        string conversationId,
        string messagePreview,
        CancellationToken ct = default);
}
