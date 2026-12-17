using RoomToRentRadar.Application.Assistant;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Assistant;

public sealed class GetAssistantConversationMessagesUseCase : IGetAssistantConversationMessagesUseCase
{
    private readonly IAssistantConversationRepository _conversations;
    private readonly IAssistantPendingActionRepository _pendingActions;
    private readonly IClock _clock;

    public GetAssistantConversationMessagesUseCase(
        IAssistantConversationRepository conversations,
        IAssistantPendingActionRepository pendingActions,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(pendingActions);
        ArgumentNullException.ThrowIfNull(clock);

        _conversations = conversations;
        _pendingActions = pendingActions;
        _clock = clock;
    }

    public async Task<PagedResult<AssistantMessageItemDto>> ExecuteAsync(
        GetAssistantConversationMessagesQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.PageNumber < 1 || query.PageSize is < 1 or > 100)
        {
            throw new DomainValidationException("Invalid paging parameters.");
        }

        var conversation = await _conversations.GetByIdForUserAsync(query.ConversationId, query.ActorUserId, ct);
        if (conversation is null)
        {
            throw new EntityNotFoundException("NOT_FOUND", "Assistant conversation was not found.");
        }

        var (messages, totalCount) = await _conversations.ListMessagesAsync(
            conversation.Id,
            query.PageNumber,
            query.PageSize,
            ct);

        var actionIds = messages
            .Where(m => !string.IsNullOrWhiteSpace(m.PendingActionId))
            .Select(m => m.PendingActionId!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var actionsById = await _pendingActions.GetByIdsAsync(actionIds, ct);
        var nowUtc = new DateTimeOffset(_clock.UtcNow, TimeSpan.Zero);

        var dtos = messages.Select(m =>
        {
            AssistantPendingActionDto? pendingDto = null;
            if (!string.IsNullOrWhiteSpace(m.PendingActionId) &&
                actionsById.TryGetValue(m.PendingActionId, out var pendingAction))
            {
                pendingDto = AiPendingActionMapper.ToDto(pendingAction, nowUtc);
            }

            return new AssistantMessageItemDto(
                m.Id,
                m.Sender,
                m.Content,
                AiPendingActionMapper.DeserializeClientActions(m.ClientActionsJson),
                pendingDto,
                m.CreatedAtUtc);
        }).ToArray();

        return new PagedResult<AssistantMessageItemDto>(dtos, totalCount, query.PageNumber, query.PageSize);
    }
}
