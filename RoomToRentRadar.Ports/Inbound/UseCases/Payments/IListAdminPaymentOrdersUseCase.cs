using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Lists payment orders for Admin review with an optional status filter (<c>operationId: listAdminPaymentOrders</c>, UC-57, BR-PAY-15).</summary>
public interface IListAdminPaymentOrdersUseCase
{
    Task<PagedResult<AdminPaymentOrderSummaryDto>> ExecuteAsync(ListAdminPaymentOrdersQuery query, CancellationToken ct = default);
}
