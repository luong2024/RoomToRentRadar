using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

public interface IListAssistantConversationsUseCase
{
    Task<PagedResult<AssistantConversationSummaryDto>> ExecuteAsync(
        ListAssistantConversationsQuery query,
        CancellationToken ct = default);
}
