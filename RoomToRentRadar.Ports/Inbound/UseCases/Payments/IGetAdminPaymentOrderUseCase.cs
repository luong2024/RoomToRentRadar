using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Gets one payment order with attempts and webhook evidence for Admin (<c>operationId: getAdminPaymentOrder</c>, UC-57, BR-PAY-15).</summary>
public interface IGetAdminPaymentOrderUseCase
{
    Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(GetAdminPaymentOrderQuery query, CancellationToken ct = default);
}
