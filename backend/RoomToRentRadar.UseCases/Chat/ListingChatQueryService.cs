using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Pagination;

namespace RoomToRentRadar.UseCases.Chat;

public sealed class ListingChatQueryService(IChatRepository chatRepository) : IListingChatQueryService
{
    public async Task<UseCaseResult<ChatConversationDto>> GetConversationAsync(
        Guid conversationId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (!ChatDtoMapper.IsParticipant(conversation, userId))
        {
            return UseCaseResult<ChatConversationDto>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        return UseCaseResult<ChatConversationDto>.Success(ChatDtoMapper.MapConversation(conversation));
    }

    public async Task<UseCaseResult<PagedResult<ChatConversationSummaryDto>>> GetConversationsAsync(
        Guid userId,
        bool asLandlord,
        ChatConversationStatus? status,
        Guid? listingId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var clampedLimit = Math.Clamp(limit, 1, ChatRules.MaxPageSize);
        var page = await chatRepository.GetConversationsForUserAsync(
            userId,
            asLandlord,
            status,
            listingId,
            cursor,
            clampedLimit,
            cancellationToken);

        return UseCaseResult<PagedResult<ChatConversationSummaryDto>>.Success(page);
    }

    public async Task<UseCaseResult<PagedResult<ChatMessageDto>>> GetMessagesAsync(
        Guid conversationId,
        Guid userId,
        string? cursor,
        int limit,
        CancellationToken cancellationToken)
    {
        var conversation = await chatRepository.GetConversationByIdAsync(conversationId, cancellationToken);
        if (conversation is null)
        {
            return UseCaseResult<PagedResult<ChatMessageDto>>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationNotFound, "Conversation was not found."));
        }

        if (!ChatDtoMapper.IsParticipant(conversation, userId))
        {
            return UseCaseResult<PagedResult<ChatMessageDto>>.Failure(
                new ApplicationError(ChatErrorCodes.ConversationForbidden, "You do not have access to this conversation."));
        }

        var clampedLimit = Math.Clamp(limit, 1, ChatRules.MaxPageSize);
        var page = await chatRepository.GetMessagesAsync(conversationId, cursor, clampedLimit, cancellationToken);
        return UseCaseResult<PagedResult<ChatMessageDto>>.Success(page);
    }
}
