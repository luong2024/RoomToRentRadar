using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.Ports.Inbound;

public interface IChatUseCase
{
    Task<UseCaseResult<ChatConversationDto>> GetOrCreateListingConversationAsync(
        Guid listingId,
        Guid studentId,
        string studentName,
        CancellationToken cancellationToken);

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

    Task<UseCaseResult<SendChatMessageResponse>> SendMessageAsync(
        Guid conversationId,
        Guid userId,
        string userDisplayName,
        string content,
        CancellationToken cancellationToken);

    Task<UseCaseResult<ChatConversationDto>> RequestHandoffAsync(
        Guid conversationId,
        Guid userId,
        string? reason,
        CancellationToken cancellationToken);

    Task<UseCaseResult<ChatConversationDto>> CloseConversationAsync(
        Guid conversationId,
        Guid userId,
        CancellationToken cancellationToken);
}
