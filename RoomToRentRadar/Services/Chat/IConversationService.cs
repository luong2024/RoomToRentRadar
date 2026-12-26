using RoomToRentRadar.Models.Chat;

namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// Segregated contract for conversation lifecycle, listing, unread count, and read receipts.
/// </summary>
public interface IConversationService
{
    Task<ChatResult<ConversationDetailModel>> CreateOrGetConversationAsync(
        string roomId,
        CancellationToken cancellationToken = default);

    Task<ChatResult<PagedConversationsResult>> GetConversationsAsync(
        int limit = 20,
        DateTimeOffset? beforeUpdatedAt = null,
        string? beforeId = null,
        CancellationToken cancellationToken = default);

    Task<ChatResult<ConversationDetailModel>> GetConversationDetailAsync(
        string conversationId,
        CancellationToken cancellationToken = default);

    Task<ChatResult<bool>> DeleteConversationAsync(string conversationId, CancellationToken cancellationToken = default);

    Task<ChatResult<int>> GetUnreadCountAsync(CancellationToken cancellationToken = default);

    Task<ChatResult<ConversationDetailModel>> MarkAsReadAsync(
        string conversationId,
        long lastReadSequence,
        CancellationToken cancellationToken = default);
}
