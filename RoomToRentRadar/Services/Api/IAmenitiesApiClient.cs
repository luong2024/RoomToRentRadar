using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Services.Api;

public enum AmenitiesFetchOutcome
{
    Found,
    NotFound,
    MissingCoordinates,
    RateLimited
}

public sealed record AmenitiesFetchResult(
    AmenitiesFetchOutcome Outcome,
    NearbyAmenitiesResponse? Amenities,
    TimeSpan? RetryAfter = null);

public interface IAmenitiesApiClient
{
    Task<AmenitiesFetchResult> GetForListingAsync(
        Guid listingId,
        CancellationToken cancellationToken = default);

    Task<AmenitiesFetchResult> GetForAreaAsync(
        double lat,
        double lng,
        IReadOnlyList<AmenityCategory>? categories = null,
        CancellationToken cancellationToken = default);
}
