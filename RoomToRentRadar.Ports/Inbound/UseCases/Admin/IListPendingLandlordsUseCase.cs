using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Lists landlords waiting for approval oldest first with paging (UC-40, BR-AUTH-03).</summary>
public interface IListPendingLandlordsUseCase
{
    Task<PagedResult<PendingLandlordDto>> ExecuteAsync(ListPendingLandlordsQuery query, CancellationToken ct = default);
}
