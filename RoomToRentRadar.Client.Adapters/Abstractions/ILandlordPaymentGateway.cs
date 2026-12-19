using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>Landlord deposit receipts (US15, ADR-016, UC-56, BR-PAY-15).</summary>
public interface ILandlordPaymentGateway
{
    [ApiOperation("listLandlordDepositReceipts")]
    Task<PagedResult<LandlordDepositReceiptDto>> ListLandlordDepositReceiptsAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default);
}
