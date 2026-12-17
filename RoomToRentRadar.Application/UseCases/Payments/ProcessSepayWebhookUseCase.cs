using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// <c>operationId: receiveSepayPaymentNotification</c> (UC-55, BR-PAY-09..11): validates the webhook
/// command and delegates authentication, normalization, dedupe and atomic evidence application to
/// <see cref="PaymentEvidenceApplier"/>.
/// </summary>
public sealed class ProcessSepayWebhookUseCase : IProcessSepayWebhookUseCase
{
    private readonly PaymentEvidenceApplier _evidenceApplier;

    public ProcessSepayWebhookUseCase(PaymentEvidenceApplier evidenceApplier)
    {
        ArgumentNullException.ThrowIfNull(evidenceApplier);
        _evidenceApplier = evidenceApplier;
    }

    public Task<SepayIpnAckDto> ExecuteAsync(
        ProcessSepayWebhookCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _evidenceApplier.ProcessWebhookAsync(command, ct);
    }
}
