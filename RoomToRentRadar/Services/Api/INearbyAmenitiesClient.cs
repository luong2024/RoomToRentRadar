using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Services.Api;

public enum NearbyAmenitiesFetchOutcome
{
    Found,
    NotFound,
    MissingCoordinates,
    RateLimited
}

public sealed record NearbyAmenitiesFetchResult(
    NearbyAmenitiesFetchOutcome Outcome,
    NearbyAmenitiesDto? Amenities,
    TimeSpan? RetryAfter = null);

public interface INearbyAmenitiesClient
{
    Task<NearbyAmenitiesFetchResult> GetForListingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default);

    Task<NearbyAmenitiesFetchResult> GetForAreaAsync(
        double latitude,
        double longitude,
        double radiusKm,
        IReadOnlyList<AmenityCategory>? categories = null,
        CancellationToken cancellationToken = default);
}
