using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class SendMessageUseCase : ISendMessageUseCase
{
    private const int MaxConcurrencyAttempts = 3;
    private readonly IConversationRepository _conversationRepository;
    private readonly IMessageRepository _messageRepository;
    private readonly IChatRealtimeService _realtimeService;
    private readonly TimeProvider _timeProvider;

    public SendMessageUseCase(
        IConversationRepository conversationRepository,
        IMessageRepository messageRepository,
        IChatRealtimeService realtimeService,
        TimeProvider timeProvider)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _messageRepository = messageRepository ?? throw new ArgumentNullException(nameof(messageRepository));
        _realtimeService = realtimeService ?? throw new ArgumentNullException(nameof(realtimeService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<MessageResponse> ExecuteAsync(Guid senderId, string conversationId, string clientMessageId, string content, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= MaxConcurrencyAttempts; attempt++)
        {
            var conversation = await ChatConversationAccess.GetForParticipantAsync(_conversationRepository, senderId, conversationId, cancellationToken);
            var duplicate = await _messageRepository.FindByClientMessageIdAsync(conversation.Id, senderId, clientMessageId, cancellationToken);
            if (duplicate is not null)
            {
                return ChatDtoMapper.ToResponse(duplicate);
            }

            var now = _timeProvider.GetUtcNow();
            var message = Message.Create(conversation.Id, senderId, clientMessageId, content, checked(conversation.LastSequence + 1), now);
            conversation.UpdateLastMessage(message, now);
            try
            {
                var saved = await _messageRepository.AppendAsync(conversation, message, cancellationToken);
                var response = ChatDtoMapper.ToResponse(saved.Message);
                if (saved.WasCreated)
                {
                    await _realtimeService.NotifyMessageReceivedAsync(conversation.TenantId, conversation.LandlordId, response, cancellationToken);
                }
                return response;
            }
            catch (ConcurrencyConflictException) when (attempt < MaxConcurrencyAttempts)
            {
                // Re-read sequence and idempotency state before retrying the same client message.
            }
        }

        throw new ConcurrencyConflictException("The message could not be appended due to repeated concurrent updates.");
    }
}
