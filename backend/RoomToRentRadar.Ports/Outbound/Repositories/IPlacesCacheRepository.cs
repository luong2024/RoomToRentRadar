using RoomToRentRadar.Ports.Models.Places;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>SQLite-backed cache for provider amenity responses (AC4).</summary>
public interface IPlacesCacheRepository
{
    Task<PlacesCacheRecord?> FindAsync(string cacheKey, CancellationToken cancellationToken);

    /// <summary>Inserts or replaces the entry for its cache key.</summary>
    Task StoreAsync(PlacesCacheRecord record, CancellationToken cancellationToken);
}
