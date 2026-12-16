using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

/// <summary><c>operationId: listAssistantConversations</c> (US17, UC-52).</summary>
public interface IListAssistantConversationsUseCase
{
    Task<PagedResult<AssistantConversationSummaryDto>> ExecuteAsync(
        ListAssistantConversationsQuery query,
        CancellationToken ct = default);
}
