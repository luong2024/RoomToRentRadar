using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Lists the authenticated payer's payment orders newest first (<c>operationId: listMyPaymentOrders</c>, UC-54, BR-PAY-15).</summary>
public interface IListMyPaymentOrdersUseCase
{
    Task<PagedResult<PaymentOrderSummaryDto>> ExecuteAsync(ListMyPaymentOrdersQuery query, CancellationToken ct = default);
}
