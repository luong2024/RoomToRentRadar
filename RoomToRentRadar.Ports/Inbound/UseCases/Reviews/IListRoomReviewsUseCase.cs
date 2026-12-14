using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Reviews;

/// <summary>
/// Lists a room's aggregated rating summary and paginated reviews newest-first (US16 AC2).
/// </summary>
public interface IListRoomReviewsUseCase
{
    Task<RoomReviewsPageDto> ExecuteAsync(
        ListRoomReviewsQuery query,
        CancellationToken ct = default);
}
