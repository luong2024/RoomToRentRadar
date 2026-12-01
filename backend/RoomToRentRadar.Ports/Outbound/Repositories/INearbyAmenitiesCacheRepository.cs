using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface INearbyAmenitiesCacheRepository
{
    Task<NearbyCacheEntry?> FindAsync(string cacheKey, CancellationToken cancellationToken);

    Task UpsertAsync(NearbyCacheEntry entry, CancellationToken cancellationToken);

    Task DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken cancellationToken);
}
