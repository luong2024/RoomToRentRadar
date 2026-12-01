using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>In-app route directions operations (US05; UC-18; BR-DIR-03..04).</summary>
public interface IDirectionsGateway
{
    [ApiOperation("getRoomDirections")]
    Task<DirectionsDto> GetRoomDirectionsAsync(string roomId, DirectionsRequest request, CancellationToken ct = default);
}
