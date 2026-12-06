using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.UseCases.Chat;

public interface IListingChatQueryService
{
    Task<UseCaseResult<ChatConversationDto>> GetConversationAsync(
        Guid conversationId,
        Guid userId,
        CancellationToken cancellationToken);

    Task<UseCaseResult<PagedResult<ChatConversationSummaryDto>>> GetConversationsAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken);

    Task<UseCaseResult<PagedResult<ChatMessageDto>>> GetMessagesAsync(
        Guid conversationId,
        Guid userId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken);
}
