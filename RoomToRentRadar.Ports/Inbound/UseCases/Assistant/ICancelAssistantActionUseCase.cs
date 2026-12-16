using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

public interface ICancelAssistantActionUseCase
{
    Task<AssistantActionExecutionDto> ExecuteAsync(
        CancelAssistantActionCommand command,
        CancellationToken ct = default);
}
