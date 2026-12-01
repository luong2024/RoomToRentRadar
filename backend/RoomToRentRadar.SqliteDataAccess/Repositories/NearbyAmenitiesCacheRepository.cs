using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class NearbyAmenitiesCacheRepository(AppDbContext dbContext)
    : INearbyAmenitiesCacheRepository
{
    public async Task<NearbyAmenitiesCacheRecord?> FindAsync(
        string key,
        CancellationToken cancellationToken)
        => await dbContext.NearbyAmenitiesCache
            .AsNoTracking()
            .Where(entry => entry.Key == key)
            .Select(entry => new NearbyAmenitiesCacheRecord(
                entry.Key,
                entry.PayloadJson,
                entry.FetchedAtUtc,
                entry.ExpiresAtUtc,
                entry.StaleUntilUtc))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task UpsertAsync(
        NearbyAmenitiesCacheRecord record,
        CancellationToken cancellationToken)
    {
        var entry = await dbContext.NearbyAmenitiesCache
            .FirstOrDefaultAsync(candidate => candidate.Key == record.Key, cancellationToken);

        if (entry is null)
        {
            dbContext.NearbyAmenitiesCache.Add(new NearbyAmenitiesCacheEntry
            {
                Key = record.Key,
                PayloadJson = record.PayloadJson,
                FetchedAtUtc = record.FetchedAtUtc,
                ExpiresAtUtc = record.ExpiresAtUtc,
                StaleUntilUtc = record.StaleUntilUtc
            });
        }
        else
        {
            entry.PayloadJson = record.PayloadJson;
            entry.FetchedAtUtc = record.FetchedAtUtc;
            entry.ExpiresAtUtc = record.ExpiresAtUtc;
            entry.StaleUntilUtc = record.StaleUntilUtc;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
