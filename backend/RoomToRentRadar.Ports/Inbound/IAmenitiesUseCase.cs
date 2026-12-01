using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Ports.Inbound;

/// <summary>
/// Nearby amenities reading, shared by the listing-detail section and the map
/// endpoint so both are served through the same cache (AC1, AC9).
/// </summary>
public interface IAmenitiesUseCase
{
    /// <summary>Grouped amenities around a published listing (AC1).</summary>
    Task<UseCaseResult<NearbyAmenitiesResponse>> GetForListingAsync(
        Guid listingId,
        CancellationToken cancellationToken);

    /// <summary>Grouped amenities around a map centre; categories filter the groups (AC9).</summary>
    Task<UseCaseResult<NearbyAmenitiesResponse>> GetForAreaAsync(
        AreaAmenitiesQuery query,
        CancellationToken cancellationToken);
}
