using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Application.Ports.Outbound;

public interface IRoomListingSpatialSearch
{
    /// <summary>Searches for verified and available room listings within a geographic boundary.</summary>
    Task<PagedResult<RoomListing>> SearchByPolygonAsync(
        GeoPolygon polygon,
        RoomSearchFilter filter,
        int pageIndex,
        int pageSize,
        CancellationToken cancellationToken = default);
}
