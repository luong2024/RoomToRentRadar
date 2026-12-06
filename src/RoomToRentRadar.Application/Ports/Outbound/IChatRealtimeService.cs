using RoomToRentRadar.Application.DTOs;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IChatRealtimeService
{
    Task NotifyConversationCreatedAsync(Guid tenantId, Guid landlordId, ConversationResponse conversation, CancellationToken cancellationToken = default);

    Task NotifyMessageReceivedAsync(Guid tenantId, Guid landlordId, MessageResponse message, CancellationToken cancellationToken = default);

    Task NotifyMessagesReadAsync(
        Guid tenantId,
        Guid landlordId,
        string conversationId,
        Guid readerId,
        long lastReadSequence,
        CancellationToken cancellationToken = default);
}
