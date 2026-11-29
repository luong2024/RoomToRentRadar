using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions.Rooms;

/// <summary>Room commute travel times operation (ISP slice of <see cref="IRoomGateway"/>).</summary>
public interface IRoomTravelTimesGateway
{
    Task<TravelTimesDto> GetRoomTravelTimesAsync(string roomId, string? campusId = null, CancellationToken ct = default);
}
