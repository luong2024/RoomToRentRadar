using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Payments;

/// <summary>Lists succeeded deposit receipts for caller-owned rooms (<c>operationId: listLandlordDepositReceipts</c>, UC-56, BR-PAY-15).</summary>
public interface IListLandlordDepositReceiptsUseCase
{
    Task<PagedResult<LandlordDepositReceiptDto>> ExecuteAsync(ListLandlordDepositReceiptsQuery query, CancellationToken ct = default);
}
