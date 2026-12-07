using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Pushes real-time chat events to connected users (ADR-009, implemented by SignalR in T14.2).
/// </summary>
public interface IRealtimeNotifierPort
{
    /// <summary>
    /// Attempts to deliver <paramref name="message"/> in real time to <paramref name="recipientUserId"/>.
    /// Returns <c>true</c> if at least one active real-time connection received the notification;
    /// returns <c>false</c> when the recipient is offline so push fallback should run (US14 AC2, BR-CHT-06).
    /// </summary>
    Task<bool> NotifyMessageReceivedAsync(string recipientUserId, MessageDto message, CancellationToken ct = default);

    Task NotifyConversationReadAsync(
        string otherUserId,
        string conversationId,
        string readerUserId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default);
}
