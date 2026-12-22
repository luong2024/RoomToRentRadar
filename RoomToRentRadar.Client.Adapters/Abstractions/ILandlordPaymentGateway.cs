using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

public interface ILandlordPaymentGateway
{
    [ApiOperation("listLandlordDepositReceipts")]
    Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordDepositReceiptsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);
}
