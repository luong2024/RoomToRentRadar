using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class GetUnreadCountUseCase : IGetUnreadCountUseCase
{
    private const int MaximumConversationsForUnreadCount = 1_000;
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

        var conversations = await _conversationRepository.GetByParticipantAsync(userId, MaximumConversationsForUnreadCount, null, cancellationToken);
        var unreadCounts = await Task.WhenAll(conversations.Select(conversation =>
            _messageRepository.CountUnreadAsync(conversation.Id, userId, conversation.GetLastReadSequence(userId), cancellationToken)));
        return new UnreadCountResponse(unreadCounts.Sum());
    }
}
