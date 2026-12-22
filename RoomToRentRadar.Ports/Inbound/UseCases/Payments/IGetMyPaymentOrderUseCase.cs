using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IGetMyPaymentOrderUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(GetMyPaymentOrderQuery query, CancellationToken ct = default);
}
