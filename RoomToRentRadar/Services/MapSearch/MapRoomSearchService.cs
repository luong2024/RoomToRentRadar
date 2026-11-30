using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.MapSearch;
using RoomToRentRadar.Models.RoomListings;

namespace RoomToRentRadar.Services.MapSearch;

internal sealed class MapRoomSearchService(IApiClient apiClient) : IMapRoomSearchService
{
    private const int PageSize = 50;
    private const string Endpoint = "api/v1/rooms/spatial-search";

    public async Task<IReadOnlyList<MapSearchRoom>> SearchAsync(
        IReadOnlyList<GeoCoordinate> boundary,
        CancellationToken cancellationToken)
    {
        var rooms = new List<MapSearchRoom>();
        var roomIds = new HashSet<string>(StringComparer.Ordinal);
        for (int page = 1; ; page++)
        {
            var result = await apiClient.PostAsync<MapSearchRequest, PagedResponse<MapSearchRoom>>(
                Endpoint, new MapSearchRequest(boundary, page, PageSize), cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();
            if (result is null || result.Page != page || result.PageSize <= 0 || result.Items is null)
                throw new InvalidDataException("The spatial search response did not contain the requested page.");

            foreach (var room in result.Items)
            {
                if (roomIds.Add(room.Id))
                    rooms.Add(room);
            }

            if (!result.HasMorePages)
                return rooms;
        }
    }
}
