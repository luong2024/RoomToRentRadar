using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Admin;

/// <summary>Lists a moderation queue oldest first with paging (UC-41, BR-LST-04..05).</summary>
public interface IListModerationRoomsUseCase
{
    Task<PagedResult<ModerationRoomSummaryDto>> ExecuteAsync(ListModerationRoomsQuery query, CancellationToken ct = default);
}
