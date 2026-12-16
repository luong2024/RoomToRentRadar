using RoomToRentRadar.Ports.Contracts.Requests.Assistant;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Assistant;

public interface ISendAssistantMessageUseCase
{
    Task<AssistantMessageResponseDto> ExecuteAsync(
        SendAssistantMessageCommand command,
        CancellationToken ct = default);
}
