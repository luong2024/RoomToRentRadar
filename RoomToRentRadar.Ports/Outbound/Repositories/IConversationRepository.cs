using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Read-model projection of a conversation header with pinned listing metadata, other party info,
/// and participant-scoped unread count (<c>docs/erd.md</c> §4.16–4.17, US14 AC1/AC3).
/// </summary>
public sealed record ConversationSummaryRow(
    string ConversationId,
    DateTime CreatedAtUtc,
    DateTime? LastMessageAtUtc,
    string? LastMessagePreview,
    int UnreadCount,
    string RoomId,
    string RoomTitle,
    string? RoomCoverThumbPath,
    long RoomMonthlyRentVnd,
    ListingStatus RoomStatus,
    DateTime RoomLastUpdatedAtUtc,
    string OtherPartyId,
    string OtherPartyDisplayName,
    UserRole OtherPartyRole);

/// <summary>Outcome of atomic get-or-create for <c>(RoomId, StudentId)</c> (BR-CHT-01).</summary>
public sealed record ConversationStartResult(Conversation Conversation, bool Created);

/// <summary>
/// Persistence port for <c>Conversations</c> and <c>ConversationParticipants</c>
/// (<c>docs/erd.md</c> §4.16–4.17, BR-CHT-01..02, -06).
/// </summary>
public interface IConversationRepository
{
    Task<ConversationStartResult> GetOrCreateAsync(Conversation conversation, CancellationToken ct = default);

    /// <summary>Returns the conversation only when <paramref name="userId"/> is Student or Landlord; otherwise null (anti-IDOR).</summary>
    Task<Conversation?> GetByIdForParticipantAsync(string conversationId, string userId, CancellationToken ct = default);

    /// <summary>Returns the conversation summary projection only when <paramref name="userId"/> is a participant; otherwise null (anti-IDOR).</summary>
    Task<ConversationSummaryRow?> GetSummaryForParticipantAsync(string conversationId, string userId, CancellationToken ct = default);

    Task<PagedResult<ConversationSummaryRow>> ListByParticipantAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default);

    Task UpdateLastMessageAsync(
        string conversationId,
        string lastMessagePreview,
        DateTime lastMessageAtUtc,
        CancellationToken ct = default);

    /// <summary>Updates <c>LastReadAtUtc</c> monotonically (never moves backwards) and returns the effective timestamp.</summary>
    Task<DateTime> UpsertLastReadAtAsync(
        string conversationId,
        string userId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default);
}
