using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.Services.Api;

public interface IChatApiClient
{
    Task<ChatConversationDto> GetOrCreateListingConversationAsync(
        Guid listingId,
        CancellationToken cancellationToken = default);

    Task<ChatConversationDto> GetConversationAsync(
        Guid conversationId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ChatConversationSummaryDto>> GetConversationsAsync(
        bool asLandlord = false,
        ChatConversationStatus? status = null,
        Guid? listingId = null,
        string? cursor = null,
        int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ChatMessageDto>> GetMessagesAsync(
        Guid conversationId,
        string? cursor = null,
        int limit = ChatRules.DefaultPageSize,
        CancellationToken cancellationToken = default);

    Task<SendChatMessageResponse> SendMessageAsync(
        Guid conversationId,
        string content,
        CancellationToken cancellationToken = default);

    Task<ChatConversationDto> RequestHandoffAsync(
        Guid conversationId,
        string? reason = null,
        CancellationToken cancellationToken = default);

    Task<ChatConversationDto> CloseConversationAsync(
        Guid conversationId,
        CancellationToken cancellationToken = default);
}
