using RoomToRentRadar.Ports.Contracts.Requests.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IReconcilePendingPaymentsUseCase
{
    Task ExecuteAsync(ReconcilePendingPaymentsCommand command, CancellationToken ct = default);
}
