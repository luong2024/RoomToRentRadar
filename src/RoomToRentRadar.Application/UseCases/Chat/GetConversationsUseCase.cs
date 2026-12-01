using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class GetConversationsUseCase : IGetConversationsUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IMessageRepository _messageRepository;

    public GetConversationsUseCase(IConversationRepository conversationRepository, IMessageRepository messageRepository)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
    }

    public async Task<PagedConversationsResponse> ExecuteAsync(Guid userId, int limit, DateTimeOffset? beforeUpdatedAt, string? beforeId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier is required.");
        }

        if (beforeUpdatedAt.HasValue != !string.IsNullOrWhiteSpace(beforeId))
            throw new RequestValidationException("cursor", "Both beforeUpdatedAt and beforeId are required.");
        var pageSize = ChatPaginationPolicy.NormalizeLimit(limit);
        var cursor = beforeUpdatedAt.HasValue ? new ConversationCursor(beforeUpdatedAt.Value, beforeId!) : null;
        var conversations = await _conversationRepository.GetByParticipantAsync(userId, pageSize + 1, cursor, cancellationToken);
        var page = conversations.Take(pageSize).ToList();
        var unreadCounts = await Task.WhenAll(page.Select(conversation =>
            _messageRepository.CountUnreadAsync(conversation.Id, userId, conversation.GetLastReadSequence(userId), cancellationToken)));
        var summaries = page.Select((conversation, index) => ChatDtoMapper.ToSummary(conversation, unreadCounts[index])).ToList();

        return new PagedConversationsResponse(
            summaries,
            conversations.Count > pageSize,
            conversations.Count > pageSize ? page[^1].UpdatedAt : null,
            conversations.Count > pageSize ? page[^1].Id : null);
    }

}

internal static class ChatPaginationPolicy
{
    private const int DefaultLimit = 20;
    private const int MaxLimit = 50;
    public static int NormalizeLimit(int limit) => limit switch
    {
        0 => DefaultLimit,
        >= 1 and <= MaxLimit => limit,
        _ => throw new RequestValidationException("limit", $"Limit must be between 1 and {MaxLimit}.")
    };
}
