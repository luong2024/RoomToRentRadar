using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IMessageRepository
{
    Task<Message?> FindByClientMessageIdAsync(
        string conversationId,
        Guid senderId,
        string clientMessageId,
        CancellationToken cancellationToken = default);

    Task<MessageAppendResult> AppendAsync(
        Conversation updatedConversation,
        Message message,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Message>> GetByConversationAsync(
        string conversationId,
        int limit,
        long? beforeSequence,
        CancellationToken cancellationToken = default);

    Task<int> CountUnreadAsync(
        string conversationId,
        Guid userId,
        long lastReadSequence,
        CancellationToken cancellationToken = default);
}

public sealed record MessageAppendResult(Message Message, bool WasCreated);
