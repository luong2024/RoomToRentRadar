using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IChatRepository
{
    Task<ChatConversation?> GetConversationByIdAsync(
        Guid conversationId,
        CancellationToken cancellationToken);

    Task<ChatConversation?> GetConversationByListingAndStudentAsync(
        Guid listingId,
        Guid studentId,
        CancellationToken cancellationToken);

    Task<Listing?> GetListingForChatAsync(
        Guid listingId,
        CancellationToken cancellationToken);

    Task<PagedResult<ChatConversationSummaryDto>> GetConversationsForUserAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken);

    Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
        Guid conversationId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ChatMessage>> GetRecentMessagesAsync(
        Guid conversationId,
        int limit,
        CancellationToken cancellationToken);

    Task<bool> TryCreateConversationAsync(
        ChatConversation conversation,
        ChatMessage welcomeMessage,
        CancellationToken cancellationToken);

    void AddMessage(ChatMessage message);
}
