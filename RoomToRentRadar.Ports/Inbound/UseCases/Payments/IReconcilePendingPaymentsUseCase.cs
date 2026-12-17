using RoomToRentRadar.Ports.Contracts.Requests.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Runs one recovery/expiry sweep for active payment orders (no HTTP route, BR-PAY-13).</summary>
public interface IReconcilePendingPaymentsUseCase
{
    Task ExecuteAsync(ReconcilePendingPaymentsCommand command, CancellationToken ct = default);
}
