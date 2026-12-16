using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

/// <summary><c>operationId: sendAssistantMessage</c> (US17, UC-50, BR-AI-01..06).</summary>
public interface ISendAssistantMessageUseCase
{
    Task<AssistantMessageResponseDto> ExecuteAsync(
        SendAssistantMessageCommand command,
        CancellationToken ct = default);
}
