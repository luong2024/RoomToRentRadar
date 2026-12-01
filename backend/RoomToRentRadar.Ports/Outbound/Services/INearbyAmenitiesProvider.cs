using RoomToRentRadar.Ports.Models.Amenities;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface INearbyAmenitiesProvider
{
    /// <summary>
    /// Runs one provider request per plan and returns one result per plan in the
    /// same order. Returns <c>null</c> when the provider is unavailable,
    /// unconfigured, over budget or returned unusable data; callers then fall back
    /// to cached data.
    /// </summary>
    Task<IReadOnlyList<AmenityPlanResult>?> SearchAsync(
        double latitude,
        double longitude,
        IReadOnlyList<AmenitySearchPlan> plans,
        CancellationToken cancellationToken);
}
