using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class GetUnreadCountUseCase : IGetUnreadCountUseCase
{
    private const int PageSize = 100;
    private const int MaxConcurrentCounts = 8;
    private readonly IConversationRepository _conversationRepository;
    private readonly IMessageRepository _messageRepository;

    public GetUnreadCountUseCase(IConversationRepository conversationRepository, IMessageRepository messageRepository)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
    }

    public async Task<UnreadCountResponse> ExecuteAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier is required.");
        }

        ConversationCursor? cursor = null;
        var total = 0;
        IReadOnlyList<RoomToRentRadar.Domain.Entities.Conversation> conversations;
        do
        {
            conversations = await _conversationRepository.GetByParticipantAsync(userId, PageSize, cursor, cancellationToken);
            foreach (var batch in conversations.Chunk(MaxConcurrentCounts))
            {
                var counts = await Task.WhenAll(batch.Select(conversation =>
                    _messageRepository.CountUnreadAsync(conversation.Id, userId, conversation.GetLastReadSequence(userId), cancellationToken)));
                total = checked(total + counts.Sum());
            }
            if (conversations.Count > 0)
                cursor = new ConversationCursor(conversations[^1].UpdatedAt, conversations[^1].Id);
        } while (conversations.Count == PageSize);
        return new UnreadCountResponse(total);
    }
}
