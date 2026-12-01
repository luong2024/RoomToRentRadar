using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Rooms;

/// <summary>Gets routed directions or straight-line fallback from an origin to a room (US05, UC-18, BR-DIR-01..03).</summary>
public interface IGetRoomDirectionsUseCase
{
    Task<DirectionsDto> ExecuteAsync(string roomId, DirectionsRequest request, CancellationToken ct = default);
}
