using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class MarkConversationAsReadUseCase : IMarkConversationAsReadUseCase
{
    private const int MaxConcurrencyAttempts = 3;
    private readonly IConversationRepository _conversationRepository;
    private readonly IChatRealtimeService _realtimeService;
    private readonly TimeProvider _timeProvider;

    public MarkConversationAsReadUseCase(IConversationRepository conversationRepository, IChatRealtimeService realtimeService, TimeProvider timeProvider)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _realtimeService = realtimeService ?? throw new ArgumentNullException(nameof(realtimeService));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ConversationResponse> ExecuteAsync(Guid userId, string conversationId, long lastReadSequence, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= MaxConcurrencyAttempts; attempt++)
        {
            var conversation = await ChatConversationAccess.GetForParticipantAsync(_conversationRepository, userId, conversationId, cancellationToken);
            try
            {
                var updated = await _conversationRepository.UpdateReadPositionAsync(
                    conversation.Id, userId, lastReadSequence, _timeProvider.GetUtcNow(), cancellationToken);
                var current = updated.Conversation;
                if (updated.WasAdvanced)
                {
                    await _realtimeService.NotifyMessagesReadAsync(
                        current.TenantId, current.LandlordId, current.Id, userId, current.GetLastReadSequence(userId), cancellationToken);
                }

                return ChatDtoMapper.ToResponse(current, userId);
            }
            catch (ConcurrencyConflictException) when (attempt < MaxConcurrencyAttempts)
            {
                // The next iteration re-reads the participant's latest read position.
            }
        }

        throw new ConcurrencyConflictException("The read position could not be updated due to repeated concurrent updates.");
    }
}
