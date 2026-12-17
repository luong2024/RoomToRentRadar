using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Runs one recovery/expiry sweep for active payment orders (BR-PAY-13, UC-55 E5/E6; no HTTP route):
/// validates the command and delegates provider lookups, verified-success recovery, expiry and
/// review flagging to <see cref="PaymentEvidenceApplier"/>.
/// </summary>
public sealed class ReconcilePendingPaymentsUseCase : IReconcilePendingPaymentsUseCase
{
    private readonly PaymentEvidenceApplier _evidenceApplier;

    public ReconcilePendingPaymentsUseCase(PaymentEvidenceApplier evidenceApplier)
    {
        ArgumentNullException.ThrowIfNull(evidenceApplier);
        _evidenceApplier = evidenceApplier;
    }

    public async Task ExecuteAsync(
        ReconcilePendingPaymentsCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await _evidenceApplier.ReconcileAsync(ct).ConfigureAwait(false);
    }
}
