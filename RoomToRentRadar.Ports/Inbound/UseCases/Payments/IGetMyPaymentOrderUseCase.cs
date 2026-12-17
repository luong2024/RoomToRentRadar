using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Gets one owned payment order with server-authoritative status (<c>operationId: getMyPaymentOrder</c>, UC-54, BR-PAY-06/15).</summary>
public interface IGetMyPaymentOrderUseCase
{
    Task<VersionedPaymentResult<PaymentOrderDetailDto>> ExecuteAsync(GetMyPaymentOrderQuery query, CancellationToken ct = default);
}
