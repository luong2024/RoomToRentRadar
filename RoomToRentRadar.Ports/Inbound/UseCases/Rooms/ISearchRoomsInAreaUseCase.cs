using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Rooms;

public interface ISearchRoomsInAreaUseCase
{
    Task<AreaSearchResultDto> ExecuteAsync(AreaSearchRequest request, CancellationToken ct = default);
}
