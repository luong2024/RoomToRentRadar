using RoomToRentRadar.Models.MapSearch;

namespace RoomToRentRadar.Services.MapSearch;

public interface IMapRoomSearchService
{
    Task<IReadOnlyList<MapSearchRoom>> SearchAsync(
        IReadOnlyList<GeoCoordinate> boundary,
        CancellationToken cancellationToken);
}
