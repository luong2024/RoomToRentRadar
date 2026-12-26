using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IConversationRepository
{
    Task<Conversation?> GetByIdAsync(string conversationId, CancellationToken cancellationToken = default);

    Task<Conversation?> FindAsync(string roomId, Guid tenantId, Guid landlordId, CancellationToken cancellationToken = default);

    Task<ConversationCreateResult> CreateIfNotExistsAsync(Conversation conversation, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Conversation>> GetByParticipantAsync(
        Guid userId,
        int limit,
        ConversationCursor? cursor,
        CancellationToken cancellationToken = default);

    Task DeleteForParticipantAsync(
        string conversationId, Guid userId, long sequence, CancellationToken cancellationToken = default);

    Task<ConversationReadUpdateResult> UpdateReadPositionAsync(
        string conversationId,
        Guid userId,
        long sequence,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);
}

public sealed record ConversationCreateResult(Conversation Conversation, bool WasCreated);
public sealed record ConversationReadUpdateResult(Conversation Conversation, bool WasAdvanced);
public sealed record ConversationCursor(DateTimeOffset UpdatedAt, string Id);
