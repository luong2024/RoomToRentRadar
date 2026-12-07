using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Tracks each participant's read watermark inside a conversation
/// (<c>docs/erd.md</c> §4.17, US14 AC3, BR-CHT-06).
/// </summary>
public sealed class ConversationParticipant
{
    public string ConversationId { get; private set; }
    public string UserId { get; private set; }
    public DateTime? LastReadAtUtc { get; private set; }

    private ConversationParticipant(string conversationId, string userId, DateTime? lastReadAtUtc)
    {
        if (string.IsNullOrWhiteSpace(conversationId))
        {
            throw new DomainValidationException("ConversationId is required.");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.");
        }

        ConversationId = conversationId.Trim();
        UserId = userId.Trim();
        LastReadAtUtc = lastReadAtUtc.HasValue ? NormalizeUtc(lastReadAtUtc.Value) : null;
    }

    public static ConversationParticipant Create(
        string conversationId,
        string userId,
        DateTime? lastReadAtUtc = null) =>
        new(conversationId, userId, lastReadAtUtc);

    public static ConversationParticipant Reconstitute(
        string conversationId,
        string userId,
        DateTime? lastReadAtUtc) =>
        new(conversationId, userId, lastReadAtUtc);

    public void MarkRead(DateTime readAtUtc)
    {
        var normalized = NormalizeUtc(readAtUtc);
        if (!LastReadAtUtc.HasValue || normalized > LastReadAtUtc.Value)
        {
            LastReadAtUtc = normalized;
        }
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
