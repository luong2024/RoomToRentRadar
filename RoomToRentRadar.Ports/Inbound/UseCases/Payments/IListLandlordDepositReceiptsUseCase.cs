using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

public interface IListLandlordDepositReceiptsUseCase
{
    Task<PagedResult<LandlordDepositReceiptDto>> ExecuteAsync(ListLandlordDepositReceiptsQuery query, CancellationToken ct = default);
}
