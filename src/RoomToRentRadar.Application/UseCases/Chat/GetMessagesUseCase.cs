using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class GetMessagesUseCase : IGetMessagesUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IMessageRepository _messageRepository;

    public GetMessagesUseCase(IConversationRepository conversationRepository, IMessageRepository messageRepository)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
    }

    public async Task<PagedMessagesResponse> ExecuteAsync(Guid userId, string conversationId, int limit, long? beforeSequence, CancellationToken cancellationToken = default)
    {
        if (beforeSequence is <= 0)
        {
            throw new RequestValidationException("beforeSequence", "BeforeSequence must be greater than zero when supplied.");
        }

        var pageSize = ChatPaginationPolicy.NormalizeLimit(limit);

        var conversation = await ChatConversationAccess.GetForParticipantAsync(_conversationRepository, userId, conversationId, cancellationToken);
        var messages = await _messageRepository.GetByConversationAsync(conversation.Id, pageSize + 1, beforeSequence, cancellationToken);
        var deletedThrough = conversation.GetDeletedThrough(userId) ?? 0;
        var visibleMessages = messages.Where(message => message.Sequence > deletedThrough).ToList();
        var page = visibleMessages.Take(pageSize).Select(ChatDtoMapper.ToResponse).ToList();
        var hasMore = visibleMessages.Count > pageSize;
        return new PagedMessagesResponse(page, hasMore, hasMore ? page[^1].Sequence : null);
    }
}
