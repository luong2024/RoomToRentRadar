using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IChatRealtimeNotifier
{
    Task NotifyMessageAsync(
        ChatConversationDto conversation,
        ChatMessageDto message,
        CancellationToken cancellationToken);

    Task NotifyConversationUpdatedAsync(
        ChatConversationDto conversation,
        CancellationToken cancellationToken);
}
