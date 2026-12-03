using System.Diagnostics;
using RoomToRentRadar.Ports.Inbound.UseCases.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Chat;

/// <summary>
/// Marks a conversation as read up to the current server time and notifies the other participant
/// (US14 AC3, UC-17, BR-CHT-02, -06, <c>operationId: markConversationRead</c>).
/// </summary>
public sealed class MarkConversationReadUseCase : IMarkConversationReadUseCase
{
    private readonly IConversationRepository _conversationRepository;
    private readonly IRealtimeNotifierPort _realtimeNotifier;
    private readonly IClock _clock;

    public MarkConversationReadUseCase(
        IConversationRepository conversationRepository,
        IRealtimeNotifierPort realtimeNotifier,
        IClock clock)
    {
        _conversationRepository = conversationRepository ?? throw new ArgumentNullException(nameof(conversationRepository));
        _realtimeNotifier = realtimeNotifier ?? throw new ArgumentNullException(nameof(realtimeNotifier));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task ExecuteAsync(string userId, string conversationId, CancellationToken ct = default)
    {
        var normalizedUserId = userId?.Trim() ?? string.Empty;
        var conversation = await ChatRulesHelper
            .GetParticipantConversationOrThrowAsync(_conversationRepository, conversationId, normalizedUserId, ct)
            .ConfigureAwait(false);

        var effectiveReadAt = await _conversationRepository
            .UpsertLastReadAtAsync(conversation.Id, normalizedUserId, _clock.UtcNow, ct)
            .ConfigureAwait(false);

        var otherUserId = conversation.GetOtherParticipantId(normalizedUserId);
        try
        {
            await _realtimeNotifier
                .NotifyConversationReadAsync(otherUserId, conversation.Id, normalizedUserId, effectiveReadAt, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"[CHAT_READ_NOTIFY_ERROR] Conversation '{conversation.Id}': {ex.Message}");
        }
    }
}
