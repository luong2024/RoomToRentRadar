using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions.Rooms;

/// <summary>Room detail and similar rooms operations (ISP slice of <see cref="IRoomGateway"/>).</summary>
public interface IRoomDetailGateway
{
    Task<RoomDetailDto> GetRoomDetailAsync(string roomId, string? campusId = null, CancellationToken ct = default);

    Task<IReadOnlyList<RoomCardDto>> GetSimilarRoomsAsync(string roomId, string? campusId = null, CancellationToken ct = default);
}
