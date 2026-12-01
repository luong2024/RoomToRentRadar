using RoomToRentRadar.Shared.Nearby;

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
    NearbyAmenitiesDto? Amenities,
    TimeSpan? RetryAfter = null);

public interface IAmenitiesApiClient
{
    Task<AmenitiesFetchResult> GetForAreaAsync(
        double lat,
        double lng,
        IReadOnlyList<AmenityCategory>? categories = null,
        CancellationToken cancellationToken = default);
}
