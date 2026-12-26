using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IListAdminPaymentOrdersUseCase
{
    Task<PagedResult<AdminPaymentOrderSummaryDto>> ExecuteAsync(ListAdminPaymentOrdersQuery query, CancellationToken ct = default);
}
