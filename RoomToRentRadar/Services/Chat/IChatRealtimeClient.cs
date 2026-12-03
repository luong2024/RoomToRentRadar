using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Services.Chat;

public interface IChatRealtimeClient : IAsyncDisposable
{
    event Action<ChatMessageDto>? MessageReceived;
    event Action<ChatConversationDto>? ConversationUpdated;

    Task EnsureConnectedAsync(CancellationToken cancellationToken = default);
    Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default);
    Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default);
    Task DisconnectAsync();
}
