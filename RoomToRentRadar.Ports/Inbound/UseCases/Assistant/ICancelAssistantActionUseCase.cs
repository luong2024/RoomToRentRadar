using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

/// <summary><c>operationId: cancelAssistantAction</c> (US17, UC-51, BR-AI-02).</summary>
public interface ICancelAssistantActionUseCase
{
    Task<AssistantActionExecutionDto> ExecuteAsync(
        CancelAssistantActionCommand command,
        CancellationToken ct = default);
}
