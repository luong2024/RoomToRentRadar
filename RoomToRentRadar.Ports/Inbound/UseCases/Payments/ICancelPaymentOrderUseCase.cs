using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface ICancelPaymentOrderUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(CancelPaymentOrderCommand command, CancellationToken ct = default);
}
