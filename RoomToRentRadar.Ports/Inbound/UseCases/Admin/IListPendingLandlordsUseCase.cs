using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

public interface IListPendingLandlordsUseCase
{
    Task<PagedResult<PendingLandlordDto>> ExecuteAsync(ListPendingLandlordsQuery query, CancellationToken ct = default);
}
