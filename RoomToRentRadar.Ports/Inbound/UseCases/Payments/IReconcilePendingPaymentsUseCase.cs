using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IReconcilePendingPaymentsUseCase
{
    Task<ReconcilePendingPaymentsResult> ExecuteAsync(
        ReconcilePendingPaymentsCommand command,
        CancellationToken ct = default);
}
