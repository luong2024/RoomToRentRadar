using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

/// <summary><c>operationId: getAssistantConversationMessages</c> (US17, UC-52).</summary>
public interface IGetAssistantConversationMessagesUseCase
{
    Task<PagedResult<AssistantMessageItemDto>> ExecuteAsync(
        GetAssistantConversationMessagesQuery query,
        CancellationToken ct = default);
}
