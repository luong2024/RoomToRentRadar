using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Ports.Models.Places;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.UseCases.Amenities;

/// <summary>
/// Serves grouped nearby amenities for a listing or a map centre (US16). Every
/// group is cached per rounded geohash cell (~150 m), radius and type-set hash;
/// a provider failure serves the stale entry inside the configured grace window
/// and otherwise yields an empty, flagged group — never an error (AC4, AC5).
/// Identical concurrent requests share a single provider call per cache key.
/// </summary>
public sealed class AmenitiesService(
    IListingLookupRepository listingRepository,
    IPlacesProvider placesProvider,
    IPlacesCacheRepository cacheRepository,
    PlacesBudgetGuard budgetGuard,
    IOptions<PlacesOptions> options,
    ILogger<AmenitiesService> logger) : IAmenitiesUseCase
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly ConcurrentDictionary<string, Task<GroupFetchOutcome>> InFlight = new();

    // The six groups resolve in parallel, but a scoped DbContext (through the
    // cache repository) does not support concurrent operations: cache reads and
    // writes are serialized per service instance.
    private readonly SemaphoreSlim _cacheGate = new(1, 1);

    public async Task<UseCaseResult<NearbyAmenitiesResponse>> GetForListingAsync(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await listingRepository.FindPublishedLocationAsync(
            listingId,
            cancellationToken);

        if (listing is null)
        {
            return UseCaseResult<NearbyAmenitiesResponse>.Failure(
                new ApplicationError(
                    AmenitiesErrorCodes.ListingNotFound,
                    "No published listing exists with the requested identifier."));
        }

        if (!IsUsableCoordinate(listing.Lat, listing.Lng))
        {
            return UseCaseResult<NearbyAmenitiesResponse>.Failure(
                new ApplicationError(
                    AmenitiesErrorCodes.ListingMissingCoordinates,
                    "The listing has no usable coordinates, so nearby amenities cannot be computed."));
        }

        var response = await CollectAsync(
            listing.Lat,
            listing.Lng,
            AmenityCategoryMapping.CategoryOrder,
            cancellationToken);

        return UseCaseResult<NearbyAmenitiesResponse>.Success(response);
    }

    public async Task<UseCaseResult<NearbyAmenitiesResponse>> GetForAreaAsync(
        AreaAmenitiesQuery query,
        CancellationToken cancellationToken)
    {
        if (!IsUsableCoordinate(query.Lat, query.Lng))
        {
            return UseCaseResult<NearbyAmenitiesResponse>.Failure(
                new ApplicationError(
                    AmenitiesErrorCodes.InvalidLocation,
                    "The supplied map location is not a valid coordinate."));
        }

        var categories = NormalizeCategories(query.Categories);
        if (categories is null)
        {
            return UseCaseResult<NearbyAmenitiesResponse>.Failure(
                new ApplicationError(
                    AmenitiesErrorCodes.InvalidCategory,
                    "None of the requested amenity categories is recognised."));
        }

        var response = await CollectAsync(query.Lat, query.Lng, categories, cancellationToken);

        return UseCaseResult<NearbyAmenitiesResponse>.Success(response);
    }

    private async Task<NearbyAmenitiesResponse> CollectAsync(
        double lat,
        double lng,
        IReadOnlyList<AmenityCategory> categories,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var resolved = await Task.WhenAll(
            categories.Select(category => ResolveGroupAsync(lat, lng, category, now, cancellationToken)));

        var fetchedAt = resolved
            .Where(group => group.FetchedAt.HasValue)
            .Select(group => group.FetchedAt!.Value)
            .DefaultIfEmpty()
            .Min();

        return new NearbyAmenitiesResponse(
            fetchedAt == default ? null : fetchedAt,
            Stale: resolved.Any(group => group.Stale),
            Unavailable: resolved.Any(group => group.Unavailable),
            Attribution: placesProvider.Attribution,
            Groups: resolved.Select(group => group.Group).ToList());
    }

    private async Task<ResolvedGroup> ResolveGroupAsync(
        double lat,
        double lng,
        AmenityCategory category,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var radiusKm = Math.Clamp(
            options.Value.RadiusKmFor(category),
            0.1d,
            AmenitiesLimits.MaxRadiusMeters / 1000d);
        var radiusMeters = (int)Math.Round(radiusKm * 1000d, MidpointRounding.AwayFromZero);
        var types = AmenityCategoryMapping.ProviderTypesByCategory[category];
        var typesHash = PlacesCacheKey.HashTypes(types);
        var cell = GeoHashCell.CellFor(lat, lng);
        var cacheKey = PlacesCacheKey.For(cell, radiusMeters, typesHash);

        var outcome = await GetOutcomeAsync(
            cacheKey,
            cell,
            radiusMeters,
            typesHash,
            category,
            lat,
            lng,
            now,
            cancellationToken);

        var items = MapItems(outcome.Places, category, lat, lng, radiusKm);
        var group = new AmenityGroupDto(category, radiusKm, items);

        return new ResolvedGroup(group, outcome.Stale, outcome.Unavailable, outcome.FetchedAt);
    }

    private async Task<GroupFetchOutcome> GetOutcomeAsync(
        string cacheKey,
        string cell,
        int radiusMeters,
        string typesHash,
        AmenityCategory category,
        double lat,
        double lng,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var cached = await FindCacheAsync(cacheKey, cancellationToken);
        if (cached is not null && cached.ExpiresAt > now)
        {
            return ParseCached(cached, stale: false)
                ?? GroupFetchOutcome.NoData();
        }

        // Single-flight per cache key: concurrent identical requests await the
        // leader's provider call instead of issuing their own (AC5).
        var leader = new TaskCompletionSource<GroupFetchOutcome>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var running = InFlight.GetOrAdd(cacheKey, leader.Task);
        if (!ReferenceEquals(running, leader.Task))
        {
            return await running.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var outcome = await FetchAndStoreAsync(
                cacheKey,
                cell,
                radiusMeters,
                typesHash,
                category,
                lat,
                lng,
                cached,
                now,
                cancellationToken).ConfigureAwait(false);

            leader.TrySetResult(outcome);
            return outcome;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The leader's own request was aborted; concurrent waiters should
            // still receive the stale/unavailable fallback instead of failing.
            leader.TrySetResult(ServeStaleOrUnavailable(cached, now));
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                "Amenity fetch for cache key {CacheKey} failed unexpectedly with {ExceptionType}.",
                cacheKey,
                ex.GetType().Name);

            var outcome = ServeStaleOrUnavailable(cached, now);
            leader.TrySetResult(outcome);
            return outcome;
        }
        finally
        {
            InFlight.TryRemove(
                new KeyValuePair<string, Task<GroupFetchOutcome>>(cacheKey, leader.Task));
        }
    }

    private async Task<GroupFetchOutcome> FetchAndStoreAsync(
        string cacheKey,
        string cell,
        int radiusMeters,
        string typesHash,
        AmenityCategory category,
        double lat,
        double lng,
        PlacesCacheRecord? cached,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (!budgetGuard.TryConsume())
        {
            logger.LogWarning(
                "Amenity provider call skipped for cache key {CacheKey}: the daily provider-call budget is exhausted.",
                cacheKey);
            return ServeStaleOrUnavailable(cached, now);
        }

        var request = new PlacesSearchRequest(
            lat,
            lng,
            radiusMeters,
            AmenityCategoryMapping.ProviderTypesByCategory[category],
            MaxResultsPerRequest());

        IReadOnlyList<PlaceResult> places;
        try
        {
            places = await placesProvider
                .SearchNearbyAsync(request, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (PlacesProviderException ex)
        {
            logger.LogWarning(
                "Amenity provider call for cache key {CacheKey} failed with code {ErrorCode}.",
                cacheKey,
                ex.Code);
            return ServeStaleOrUnavailable(cached, now);
        }

        var usable = places.Where(IsUsablePlace).ToArray();
        var record = new PlacesCacheRecord(
            cacheKey,
            cell,
            radiusMeters,
            typesHash,
            JsonSerializer.Serialize(usable, PayloadJsonOptions),
            placesProvider.Attribution,
            placesProvider.ProviderName,
            now,
            now.AddDays(CacheTtlDays()));

        await StoreCacheAsync(record, cacheKey, cancellationToken).ConfigureAwait(false);

        return GroupFetchOutcome.Served(usable, now, stale: false);
    }

    private async Task<PlacesCacheRecord?> FindCacheAsync(
        string cacheKey,
        CancellationToken cancellationToken)
    {
        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await cacheRepository.FindAsync(cacheKey, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    private async Task StoreCacheAsync(
        PlacesCacheRecord record,
        string cacheKey,
        CancellationToken cancellationToken)
    {
        await _cacheGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await cacheRepository.StoreAsync(record, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A cache write failure must not fail the request: the results are
            // still served, only the next request has to call the provider again.
            logger.LogWarning(
                "Amenity cache store for cache key {CacheKey} failed with {ExceptionType}.",
                cacheKey,
                ex.GetType().Name);
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    private GroupFetchOutcome ServeStaleOrUnavailable(
        PlacesCacheRecord? cached,
        DateTime now)
    {
        if (cached is not null)
        {
            var graceDays = Math.Max(0, options.Value.StaleGraceDays);
            if (cached.ExpiresAt.AddDays(graceDays) > now)
            {
                var stale = ParseCached(cached, stale: true);
                if (stale is not null)
                {
                    return stale;
                }
            }
        }

        return GroupFetchOutcome.NoData();
    }

    private static GroupFetchOutcome? ParseCached(PlacesCacheRecord record, bool stale)
    {
        try
        {
            var places = JsonSerializer.Deserialize<PlaceResult[]>(
                record.PayloadJson,
                PayloadJsonOptions);
            return places is null
                ? null
                : GroupFetchOutcome.Served(places, record.FetchedAt, stale);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private List<NearbyAmenityDto> MapItems(
        IReadOnlyList<PlaceResult> places,
        AmenityCategory category,
        double lat,
        double lng,
        double radiusKm)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<(NearbyAmenityDto Item, double DistanceKm)>();

        foreach (var place in places)
        {
            if (!seen.Add(place.ProviderId))
            {
                continue;
            }

            if (AmenityCategoryMapping.MapCategory(place.Types) != category)
            {
                continue;
            }

            // Provider distances are never trusted: the distance shown comes
            // from the shared haversine helper (AC3).
            var distanceKm = GeoDistance.HaversineKm(lat, lng, place.Lat, place.Lng);
            if (distanceKm > radiusKm)
            {
                continue;
            }

            items.Add((
                new NearbyAmenityDto(
                    place.ProviderId,
                    place.Name,
                    category,
                    place.Lat,
                    place.Lng,
                    Math.Round(distanceKm, 3, MidpointRounding.AwayFromZero),
                    place.Address,
                    place.Rating),
                distanceKm));
        }

        return items
            .OrderBy(entry => entry.DistanceKm)
            .ThenBy(entry => entry.Item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Item.Id, StringComparer.Ordinal)
            .Take(MaxResultsPerGroup())
            .Select(entry => entry.Item)
            .ToList();
    }

    /// <summary>
    /// Null/empty means "all six groups"; otherwise the requested categories in
    /// the fixed response order. Null when a non-empty filter matched nothing.
    /// </summary>
    private static IReadOnlyList<AmenityCategory>? NormalizeCategories(
        IReadOnlyList<AmenityCategory>? categories)
    {
        if (categories is null || categories.Count == 0)
        {
            return AmenityCategoryMapping.CategoryOrder;
        }

        var requested = categories.ToHashSet();
        var known = AmenityCategoryMapping.CategoryOrder
            .Where(requested.Contains)
            .ToList();

        return known.Count == 0 ? null : known;
    }

    private int MaxResultsPerGroup() => Math.Clamp(
        options.Value.MaxResultsPerGroup,
        1,
        AmenitiesLimits.MaxResultsPerGroupCeiling);

    private int MaxResultsPerRequest() => Math.Clamp(
        MaxResultsPerGroup(),
        1,
        AmenitiesLimits.MaxResultsPerProviderRequest);

    private int CacheTtlDays() => Math.Clamp(options.Value.CacheTtlDays, 1, 30);

    private static bool IsUsablePlace(PlaceResult place)
        => !string.IsNullOrWhiteSpace(place.ProviderId)
           && !string.IsNullOrWhiteSpace(place.Name)
           && IsUsableCoordinate(place.Lat, place.Lng);

    /// <summary>
    /// A stored listing without coordinates has both values at zero; the schema
    /// has no nullable columns, so (0, 0) is treated as "unset" (AC10).
    /// </summary>
    private static bool IsUsableCoordinate(double lat, double lng)
        => double.IsFinite(lat)
           && double.IsFinite(lng)
           && lat is >= -90d and <= 90d
           && lng is >= -180d and <= 180d
           && !(lat == 0d && lng == 0d);

    private sealed record ResolvedGroup(
        AmenityGroupDto Group,
        bool Stale,
        bool Unavailable,
        DateTime? FetchedAt);

    private sealed record GroupFetchOutcome(
        IReadOnlyList<PlaceResult> Places,
        DateTime? FetchedAt,
        bool Stale,
        bool Unavailable)
    {
        public static GroupFetchOutcome Served(
            IReadOnlyList<PlaceResult> places,
            DateTime fetchedAt,
            bool stale)
            => new(places, fetchedAt, stale, false);

        public static GroupFetchOutcome NoData()
            => new([], null, false, true);
    }
}
