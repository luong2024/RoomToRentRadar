using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Pushes real-time chat events to connected users (ADR-009, implemented by SignalR in T14.2).
/// </summary>
public interface IRealtimeNotifierPort
{
    Task NotifyMessageReceivedAsync(string recipientUserId, MessageDto message, CancellationToken ct = default);

    Task NotifyConversationReadAsync(
        string otherUserId,
        string conversationId,
        string readerUserId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default);
}
