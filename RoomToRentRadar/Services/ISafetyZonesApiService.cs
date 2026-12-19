using Refit;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Services;

public interface ISafetyZonesApiService
{
    [Get("/api/v1/map/safety-zones")]
    Task<SafetyZoneCollectionDto> GetZonesAsync(CancellationToken cancellationToken = default);
}
