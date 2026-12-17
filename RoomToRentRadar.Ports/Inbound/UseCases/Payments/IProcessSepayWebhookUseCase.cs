using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Authenticates, normalizes, dedupes and applies a SePay IPN (<c>operationId: receiveSepayPaymentNotification</c>, UC-55, BR-PAY-09..11).</summary>
public interface IProcessSepayWebhookUseCase
{
    Task<SepayIpnAckDto> ExecuteAsync(ProcessSepayWebhookCommand command, CancellationToken ct = default);
}
