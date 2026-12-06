using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Notifications;

/// <summary>
/// Safe no-op realtime notifier until T14.2 wires SignalR <c>ChatHub</c>.
/// </summary>
public sealed class NullRealtimeNotifierAdapter : IRealtimeNotifierPort
{
    public Task<bool> NotifyMessageReceivedAsync(string recipientUserId, MessageDto message, CancellationToken ct = default) =>
        Task.FromResult(false);

    public Task NotifyConversationReadAsync(
        string otherUserId,
        string conversationId,
        string readerUserId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default) =>
        Task.CompletedTask;
}
