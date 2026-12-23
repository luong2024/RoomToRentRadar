using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IProcessSepayWebhookUseCase
{
    Task<SepayIpnAckDto> ExecuteAsync(ProcessSepayWebhookCommand command, CancellationToken ct = default);
}
