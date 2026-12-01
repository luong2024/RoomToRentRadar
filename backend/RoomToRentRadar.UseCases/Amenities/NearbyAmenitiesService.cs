using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Amenities;
using RoomToRentRadar.UseCases.Listings;

namespace RoomToRentRadar.UseCases.Amenities;

public sealed class NearbyAmenitiesService(
    IListingLookupRepository listingRepository,
    INearbyAmenitiesProvider provider,
    INearbyAmenitiesCacheRepository cacheRepository,
    IOptions<NearbyAmenitiesOptions> options) : INearbyAmenitiesUseCase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FetchLocks = new();
    private static readonly JsonSerializerOptions CacheJson = new(JsonSerializerDefaults.Web);

    public async Task<UseCaseResult<NearbyAmenitiesDto>> GetNearbyAmenitiesAsync(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var listing = await listingRepository.FindPublishedLocationAsync(
            listingId,
            cancellationToken);

        if (listing is null)
        {
            return UseCaseResult<NearbyAmenitiesDto>.Failure(
                new ApplicationError(
                    ListingErrorCodes.NotFound,
                    "No listing exists with the requested identifier."));
        }

        if (listing.Lat == 0d && listing.Lng == 0d)
        {
            return UseCaseResult<NearbyAmenitiesDto>.Failure(
                new ApplicationError(
                    NearbyAmenitiesErrorCodes.ListingMissingCoordinates,
                    "The listing has no coordinates, so nearby amenities cannot be computed."));
        }

        var settings = options.Value;
        var plans = AmenitySearchPlanner.CreatePlans(settings);
        var cell = GeoCellKey.Encode(listing.Lat, listing.Lng);
        var keys = plans
            .Select(plan => GeoCellKey.CreateCacheKey(cell, plan.RadiusKm, plan.IncludedTypes))
            .ToArray();

        var records = new NearbyAmenitiesCacheRecord?[plans.Count];
        for (var index = 0; index < plans.Count; index++)
        {
            records[index] = await cacheRepository.FindAsync(keys[index], cancellationToken);
        }

        var providerFailed = false;
        var pending = FindPendingFetches(records, DateTime.UtcNow);

        if (pending.Count > 0)
        {
            // Identical requests for the same cell share one provider fill, so the
            // concurrent providers do not duplicate paid Nearby Search calls.
            var gate = FetchLocks.GetOrAdd(cell, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                // Another request may have filled the cache while this one waited
                // on the gate, so the fresh state has to be re-read, not trusted
                // from the pre-gate snapshot.
                for (var index = 0; index < plans.Count; index++)
                {
                    records[index] = await cacheRepository.FindAsync(
                        keys[index],
                        cancellationToken);
                }

                pending = FindPendingFetches(records, DateTime.UtcNow);

                if (pending.Count > 0)
                {
                    var plansToFetch = pending.Select(index => plans[index]).ToArray();
                    var results = await provider.SearchAsync(
                            listing.Lat,
                            listing.Lng,
                            plansToFetch,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (results is null)
                    {
                        providerFailed = true;
                    }
                    else
                    {
                        var fetchedAt = DateTime.UtcNow;

                        for (var position = 0; position < pending.Count; position++)
                        {
                            var index = pending[position];
                            if (position >= results.Count)
                            {
                                providerFailed = true;
                                continue;
                            }

                            var result = results[position];

                            var record = new NearbyAmenitiesCacheRecord(
                                keys[index],
                                JsonSerializer.Serialize(result.Places.ToArray(), CacheJson),
                                fetchedAt,
                                fetchedAt.AddDays(settings.CacheTtlDays),
                                fetchedAt.AddDays(settings.CacheTtlDays + settings.StaleGraceDays));

                            await cacheRepository.UpsertAsync(record, cancellationToken);
                            records[index] = record;
                        }
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }

        var now = DateTime.UtcNow;
        var usable = new List<(NearbyAmenitiesCacheRecord Record, bool IsStale)>();
        var placesById = new Dictionary<string, ProviderPlace>(StringComparer.Ordinal);

        for (var index = 0; index < plans.Count; index++)
        {
            var record = records[index];
            if (record is null)
            {
                continue;
            }

            var isFresh = now < record.ExpiresAtUtc;
            var isWithinGrace = !isFresh && now < record.StaleUntilUtc;
            if (!isFresh && !isWithinGrace)
            {
                continue;
            }

            var places = DeserializePlaces(record.PayloadJson);
            if (places is null)
            {
                continue;
            }

            usable.Add((record, !isFresh));

            foreach (var place in places)
            {
                placesById.TryAdd(place.ProviderId, place);
            }
        }

        var unavailable = providerFailed && usable.Count == 0;
        var stale = usable.Any(entry => entry.IsStale);
        var fetchedAtUtc = usable.Count > 0
            ? usable.Min(entry => entry.Record.FetchedAtUtc)
            : DateTime.UtcNow;

        var groups = BuildGroups(placesById.Values, listing.Lat, listing.Lng, settings);

        return UseCaseResult<NearbyAmenitiesDto>.Success(
            new NearbyAmenitiesDto(
                listingId,
                groups,
                fetchedAtUtc,
                stale,
                unavailable,
                settings.AttributionText));
    }

    private static List<int> FindPendingFetches(
        NearbyAmenitiesCacheRecord?[] records,
        DateTime now)
    {
        var pending = new List<int>();

        for (var index = 0; index < records.Length; index++)
        {
            if (records[index] is null || now >= records[index]!.ExpiresAtUtc)
            {
                pending.Add(index);
            }
        }

        return pending;
    }

    private static IReadOnlyList<NearbyAmenityGroupDto> BuildGroups(
        IEnumerable<ProviderPlace> places,
        double listingLat,
        double listingLng,
        NearbyAmenitiesOptions settings)
    {
        var buckets = Enum.GetValues<AmenityCategory>()
            .ToDictionary(category => category, _ => new List<NearbyAmenityItemDto>());

        foreach (var place in places)
        {
            var category = AmenityCategoryMapper.Map(place.Types);
            if (category is null)
            {
                continue;
            }

            var distanceKm = GeoDistance.HaversineKm(
                listingLat,
                listingLng,
                place.Lat,
                place.Lng);

            buckets[category.Value].Add(new NearbyAmenityItemDto(
                place.Name,
                place.Lat,
                place.Lng,
                (int)Math.Round(distanceKm * 1000d, MidpointRounding.AwayFromZero),
                AmenityDistanceFormatter.Format(distanceKm),
                place.Address,
                place.Rating));
        }

        var limit = Math.Max(1, settings.MaxResultsPerGroup);

        return buckets
            .Select(bucket => new NearbyAmenityGroupDto(
                bucket.Key,
                bucket.Value
                    .OrderBy(item => item.DistanceMeters)
                    .ThenBy(item => item.Name, StringComparer.Ordinal)
                    .Take(limit)
                    .ToArray()))
            .OrderBy(group => group.Items.Count == 0 ? 1 : 0)
            .ThenBy(group => group.Items.Count == 0 ? int.MaxValue : group.Items[0].DistanceMeters)
            .ThenBy(group => (int)group.Category)
            .ToArray();
    }

    private static ProviderPlace[]? DeserializePlaces(string payloadJson)
    {
        try
        {
            return JsonSerializer.Deserialize<ProviderPlace[]>(payloadJson, CacheJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
