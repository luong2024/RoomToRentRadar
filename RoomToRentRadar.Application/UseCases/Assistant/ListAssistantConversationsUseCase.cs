using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;
using RoomToRentRadar.Ports.Inbound.UseCases.Assistant;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Assistant;

public sealed class ListAssistantConversationsUseCase : IListAssistantConversationsUseCase
{
    private readonly IAssistantConversationRepository _conversations;

    public ListAssistantConversationsUseCase(IAssistantConversationRepository conversations)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    public async Task<PagedResult<AssistantConversationSummaryDto>> ExecuteAsync(
        ListAssistantConversationsQuery query,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.PageNumber < 1 || query.PageSize is < 1 or > 50)
        {
            throw new DomainValidationException("Invalid paging parameters.");
        }

        var (items, totalCount) = await _conversations.ListForUserAsync(
            query.ActorUserId,
            query.PageNumber,
            query.PageSize,
            ct);

        var dtos = items
            .Select(c => new AssistantConversationSummaryDto(c.Id, c.Title, c.CreatedAtUtc, c.UpdatedAtUtc))
            .ToArray();

        return new PagedResult<AssistantConversationSummaryDto>(dtos, totalCount, query.PageNumber, query.PageSize);
    }
}
