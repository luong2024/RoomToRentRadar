using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Places;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class PlacesCacheRepository(AppDbContext dbContext) : IPlacesCacheRepository
{
    public async Task<PlacesCacheRecord?> FindAsync(
        string cacheKey,
        CancellationToken cancellationToken)
        => await dbContext.PlacesCacheEntries
            .AsNoTracking()
            .Where(entry => entry.CacheKey == cacheKey)
            .Select(entry => new PlacesCacheRecord(
                entry.CacheKey,
                entry.Cell,
                entry.RadiusMeters,
                entry.TypesHash,
                entry.PayloadJson,
                entry.Attribution,
                entry.ProviderId,
                entry.FetchedAt,
                entry.ExpiresAt))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task StoreAsync(PlacesCacheRecord record, CancellationToken cancellationToken)
    {
        var entry = await dbContext.PlacesCacheEntries
            .FirstOrDefaultAsync(candidate => candidate.CacheKey == record.CacheKey, cancellationToken);

        if (entry is null)
        {
            entry = new PlaceCacheEntry { CacheKey = record.CacheKey };
            dbContext.PlacesCacheEntries.Add(entry);
        }

        entry.Cell = record.Cell;
        entry.RadiusMeters = record.RadiusMeters;
        entry.TypesHash = record.TypesHash;
        entry.PayloadJson = record.PayloadJson;
        entry.Attribution = record.Attribution;
        entry.ProviderId = record.ProviderId;
        entry.FetchedAt = record.FetchedAt;
        entry.ExpiresAt = record.ExpiresAt;

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
