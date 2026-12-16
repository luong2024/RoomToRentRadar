using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

public interface IConfirmAssistantActionUseCase
{
    Task<AssistantActionExecutionDto> ExecuteAsync(
        ConfirmAssistantActionCommand command,
        CancellationToken ct = default);
}
