using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Read-only access to previously cached room search pages and details so screens can
/// show saved content before firing the background network revalidation (ADR-004).
/// </summary>
public interface ICachedRoomReader
{
    Task<PagedResult<RoomCardDto>?> PeekFirstPageAsync(
        RoomSearchRequest request,
        CancellationToken ct = default);

    Task<RoomDetailDto?> PeekRoomDetailAsync(
        string roomId,
        string? campusId = null,
        CancellationToken ct = default);
}
