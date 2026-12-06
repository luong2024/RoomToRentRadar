using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Nearby;
using RoomToRentRadar.Shared.Serialization;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.UseCases.Nearby;

public sealed class NearbyAmenitiesService(
    IListingLookupRepository listingRepository,
    IPlacesProvider placesProvider,
    INearbyAmenitiesCacheRepository cacheRepository,
    IMemoryCache cache,
    IOptions<NearbyOptions> options) : INearbyAmenitiesUseCase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FetchLocks = new();

    // Short-lived negative cache: a failing provider is not retried on every request.
    private static readonly TimeSpan NegativeCacheLifetime = TimeSpan.FromSeconds(60);

    public async Task<UseCaseResult<NearbyAmenitiesDto>> GetForListingAsync(
        Guid listingId,
        IReadOnlyList<AmenityCategory>? categories,
        CancellationToken cancellationToken)
    {
        var listing = await listingRepository.FindPublishedLocationAsync(
            listingId,
            cancellationToken);

        if (listing is null)
        {
            return UseCaseResult<NearbyAmenitiesDto>.Failure(new ApplicationError(
                ListingErrorCodes.NotFound,
                "No listing exists with the requested identifier."));
        }

        return UseCaseResult<NearbyAmenitiesDto>.Success(
            await CollectAsync(listing.Lat, listing.Lng, null, categories, cancellationToken));
    }

    public async Task<UseCaseResult<NearbyAmenitiesDto>> GetForLocationAsync(
        double latitude,
        double longitude,
        double? radiusKm,
        IReadOnlyList<AmenityCategory>? categories,
        CancellationToken cancellationToken)
        => UseCaseResult<NearbyAmenitiesDto>.Success(
            await CollectAsync(latitude, longitude, radiusKm, categories, cancellationToken));

    private async Task<NearbyAmenitiesDto> CollectAsync(
        double latitude,
        double longitude,
        double? radiusKm,
        IReadOnlyList<AmenityCategory>? categories,
        CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var geohash = GeohashCell.Encode(latitude, longitude);
        var (cellLatitude, cellLongitude) = GeohashCell.DecodeCenter(geohash);
        var plans = NearbyRequestPlanner.Plan(cellLatitude, cellLongitude, categories, radiusKm);

        // Plans share a cell anchor but differ by radius, so their provider calls are
        // independent. Running them in parallel keeps the slowest provider response,
        // not the sum of all responses, as the request budget.
        var loads = await Task.WhenAll(plans
            .Select(plan => LoadAsync(
                NearbyCacheKey.Build(
                    geohash,
                    plan.RadiusKm,
                    plan.Categories,
                    placesProvider.ProviderKey),
                geohash,
                plan,
                nowUtc,
                cancellationToken)));

        var groups = new List<NearbyAmenityGroupDto>();
        var anyStale = false;
        var anyFailed = false;
        var refreshAttempted = false;
        DateTime? oldestFetchedAtUtc = null;

        foreach (var (plan, (payload, refreshed)) in plans.Zip(loads))
        {
            refreshAttempted |= refreshed;

            if (payload is null)
            {
                // The provider failed and no stale entry was left to serve.
                anyFailed = true;
                continue;
            }

            anyStale |= payload.Stale;
            if (oldestFetchedAtUtc is null || payload.FetchedAtUtc < oldestFetchedAtUtc)
            {
                oldestFetchedAtUtc = payload.FetchedAtUtc;
            }

            groups.AddRange(BuildGroups(payload.Items, plan, latitude, longitude));
        }

        if (refreshAttempted)
        {
            var cleanupCutoffUtc = nowUtc.AddHours(-Math.Max(0, options.Value.StaleGraceHours));
            await cacheRepository.DeleteExpiredAsync(cleanupCutoffUtc, cancellationToken);
        }

        // Unavailable reports provider failures only; a successful search with zero
        // matches is a legitimate (and cacheable) empty area.
        var hasData = groups.Count > 0;
        return new NearbyAmenitiesDto(
            hasData ? oldestFetchedAtUtc ?? nowUtc : nowUtc,
            hasData && anyStale,
            anyFailed,
            hasData ? placesProvider.Attribution : null,
            groups);
    }

    private async Task<(ServedPayload? Payload, bool RefreshAttempted)> LoadAsync(
        string cacheKey,
        string geohash,
        PlacesSearchRequest plan,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var entry = await cacheRepository.FindAsync(cacheKey, cancellationToken);
        if (entry is not null && entry.ExpiresAtUtc > nowUtc)
        {
            return (ToPayload(entry, stale: false), false);
        }

        if (cache.TryGetValue(cacheKey, out _))
        {
            return (StalePayload(entry, nowUtc), false);
        }

        // GetOrCreateAsync does not deduplicate concurrent async factories, so a
        // per-key gate keeps N simultaneous requests down to one provider call.
        var gate = FetchLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        try
        {
            entry = await cacheRepository.FindAsync(cacheKey, cancellationToken);
            if (entry is not null && entry.ExpiresAtUtc > nowUtc)
            {
                return (ToPayload(entry, stale: false), true);
            }

            if (cache.TryGetValue(cacheKey, out _))
            {
                return (StalePayload(entry, nowUtc), true);
            }

            var fetched = await placesProvider.SearchAsync(plan, cancellationToken)
                .ConfigureAwait(false);

            if (fetched is not null)
            {
                var fetchedAtUtc = DateTime.UtcNow;
                var items = MapItems(fetched.Places, plan);
                var expiresAtUtc = fetchedAtUtc.AddDays(Math.Max(1, options.Value.CacheTtlDays));
                var staleUntilUtc = expiresAtUtc.AddHours(Math.Max(0, options.Value.StaleGraceHours));

                await cacheRepository.UpsertAsync(
                    new NearbyCacheEntry(
                        cacheKey,
                        geohash,
                        plan.RadiusKm,
                        string.Join('+', plan.Categories.Select(AmenityCategoryWire.ToWireValue)),
                        JsonSerializer.Serialize(items, ApiJson.Options),
                        fetchedAtUtc,
                        expiresAtUtc,
                        staleUntilUtc,
                        placesProvider.Attribution),
                    cancellationToken);

                return (new ServedPayload(items, fetchedAtUtc, Stale: false), true);
            }

            cache.Set(cacheKey, true, new MemoryCacheEntryOptions
            {
                Size = 1,
                AbsoluteExpirationRelativeToNow = NegativeCacheLifetime
            });

            return (StalePayload(entry, nowUtc), true);
        }
        finally
        {
            gate.Release();
        }
    }

    private static ServedPayload? StalePayload(NearbyCacheEntry? entry, DateTime nowUtc)
        => entry is not null && entry.StaleUntilUtc > nowUtc
            ? ToPayload(entry, stale: true)
            : null;

    private static ServedPayload? ToPayload(NearbyCacheEntry entry, bool stale)
    {
        var items = JsonSerializer.Deserialize<List<NearbyAmenityItemDto>>(
            entry.PayloadJson,
            ApiJson.Options);
        return items is null ? null : new ServedPayload(items, entry.FetchedAtUtc, stale);
    }

    private static IReadOnlyList<NearbyAmenityItemDto> MapItems(
        IReadOnlyList<PlacesPlace> places,
        PlacesSearchRequest plan)
    {
        var items = new List<NearbyAmenityItemDto>();
        foreach (var place in places)
        {
            if (!PlacesTypeMapper.TryMap(place, out var category)
                || !plan.Categories.Contains(category))
            {
                continue;
            }

            var distanceKm = GeoDistance.HaversineKm(
                plan.Latitude,
                plan.Longitude,
                place.Latitude,
                place.Longitude);
            if (distanceKm > plan.RadiusKm)
            {
                continue;
            }

            items.Add(new NearbyAmenityItemDto(
                place.Name,
                category,
                ToMeters(plan.Latitude, plan.Longitude, place.Latitude, place.Longitude),
                place.Latitude,
                place.Longitude,
                place.Address,
                place.Rating));
        }

        return items;
    }

    private static IEnumerable<NearbyAmenityGroupDto> BuildGroups(
        IReadOnlyList<NearbyAmenityItemDto> items,
        PlacesSearchRequest plan,
        double anchorLatitude,
        double anchorLongitude)
    {
        var radiusM = plan.RadiusKm * 1000d;

        // Distances are recomputed from the current anchor: cache entries are shared
        // by every anchor in the same cell, so the stored distance cannot be reused.
        return items
            .Where(item => plan.Categories.Contains(item.Category))
            .Select(item => item with
            {
                DistanceM = ToMeters(anchorLatitude, anchorLongitude, item.Latitude, item.Longitude)
            })
            .Where(item => item.DistanceM <= radiusM)
            .GroupBy(item => item.Category)
            .OrderBy(group => group.Key)
            .Select(group => new NearbyAmenityGroupDto(
                group.Key,
                plan.RadiusKm,
                group.OrderBy(item => item.DistanceM)
                    .ThenBy(item => item.Name, StringComparer.Ordinal)
                    .Take(NearbyLimits.MaxPerGroup)
                    .ToList()))
            .Where(group => group.Items.Count > 0)
            .ToList();
    }

    private static int ToMeters(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude)
        => (int)Math.Round(
            GeoDistance.HaversineKm(fromLatitude, fromLongitude, toLatitude, toLongitude) * 1000d,
            MidpointRounding.AwayFromZero);

    private sealed record ServedPayload(
        IReadOnlyList<NearbyAmenityItemDto> Items,
        DateTime FetchedAtUtc,
        bool Stale);
}
