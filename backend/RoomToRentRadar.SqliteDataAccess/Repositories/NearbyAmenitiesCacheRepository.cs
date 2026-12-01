using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.SqliteDataAccess.Entities;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class NearbyAmenitiesCacheRepository(AppDbContext dbContext)
    : INearbyAmenitiesCacheRepository
{
    public async Task<NearbyCacheEntry?> FindAsync(string cacheKey, CancellationToken cancellationToken)
    {
        var entry = await dbContext.NearbyAmenitiesCache
            .AsNoTracking()
            .FirstOrDefaultAsync(cached => cached.CacheKey == cacheKey, cancellationToken);

        return entry is null
            ? null
            : new NearbyCacheEntry(
                entry.CacheKey,
                entry.GeoHash,
                entry.RadiusKm,
                entry.CategoryCodes,
                entry.PayloadJson,
                entry.FetchedAtUtc,
                entry.ExpiresAtUtc,
                entry.StaleUntilUtc,
                entry.Attribution);
    }

    public async Task UpsertAsync(NearbyCacheEntry entry, CancellationToken cancellationToken)
    {
        var affected = await dbContext.NearbyAmenitiesCache
            .Where(cached => cached.CacheKey == entry.CacheKey)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(cached => cached.GeoHash, entry.GeoHash)
                    .SetProperty(cached => cached.RadiusKm, entry.RadiusKm)
                    .SetProperty(cached => cached.CategoryCodes, entry.CategoryCodes)
                    .SetProperty(cached => cached.PayloadJson, entry.PayloadJson)
                    .SetProperty(cached => cached.FetchedAtUtc, entry.FetchedAtUtc)
                    .SetProperty(cached => cached.ExpiresAtUtc, entry.ExpiresAtUtc)
                    .SetProperty(cached => cached.StaleUntilUtc, entry.StaleUntilUtc)
                    .SetProperty(cached => cached.Attribution, entry.Attribution),
                cancellationToken);

        if (affected > 0)
        {
            return;
        }

        dbContext.NearbyAmenitiesCache.Add(new NearbyAmenitiesCacheEntry
        {
            CacheKey = entry.CacheKey,
            GeoHash = entry.GeoHash,
            RadiusKm = entry.RadiusKm,
            CategoryCodes = entry.CategoryCodes,
            PayloadJson = entry.PayloadJson,
            FetchedAtUtc = entry.FetchedAtUtc,
            ExpiresAtUtc = entry.ExpiresAtUtc,
            StaleUntilUtc = entry.StaleUntilUtc,
            Attribution = entry.Attribution
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public Task DeleteExpiredAsync(DateTime cutoffUtc, CancellationToken cancellationToken)
        => dbContext.NearbyAmenitiesCache
            .Where(cached => cached.ExpiresAtUtc < cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken);
}
