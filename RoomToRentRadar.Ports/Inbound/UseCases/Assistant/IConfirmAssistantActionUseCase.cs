using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

/// <summary><c>operationId: confirmAssistantAction</c> (US17, UC-51, BR-AI-02, BR-AI-03).</summary>
public interface IConfirmAssistantActionUseCase
{
    Task<AssistantActionExecutionDto> ExecuteAsync(
        ConfirmAssistantActionCommand command,
        CancellationToken ct = default);
}
