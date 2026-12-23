using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IGetAdminPaymentOrderUseCase
{
    Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(GetAdminPaymentOrderQuery query, CancellationToken ct = default);
}
