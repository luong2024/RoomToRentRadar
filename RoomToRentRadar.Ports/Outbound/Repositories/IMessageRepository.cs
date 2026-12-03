using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Outcome of idempotent message insertion by <c>(SenderId, ClientMessageId)</c> (BR-CHT-04).</summary>
public sealed record MessageInsertResult(Message Message, bool Inserted);

/// <summary>
/// Persistence port for append-only <c>Messages</c> (<c>docs/erd.md</c> §4.18, US14 AC4, BR-CHT-04).
/// </summary>
public interface IMessageRepository
{
    Task<MessageInsertResult> AddIdempotentAsync(Message message, CancellationToken ct = default);

    /// <summary>
    /// Returns up to <paramref name="limit"/> messages ordered newest-first (<c>SentAtUtc DESC, Id DESC</c>),
    /// strictly before <paramref name="beforeSentAtUtc"/> / <paramref name="beforeId"/> when provided.
    /// </summary>
    Task<IReadOnlyList<Message>> ListPageAsync(
        string conversationId,
        DateTime? beforeSentAtUtc,
        string? beforeId,
        int limit,
        CancellationToken ct = default);
}
