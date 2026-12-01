using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Ports.Inbound;

public interface INearbyAmenitiesUseCase
{
    Task<UseCaseResult<NearbyAmenitiesDto>> GetForListingAsync(
        Guid listingId,
        IReadOnlyList<AmenityCategory>? categories,
        CancellationToken cancellationToken);

    Task<UseCaseResult<NearbyAmenitiesDto>> GetForLocationAsync(
        double latitude,
        double longitude,
        double? radiusKm,
        IReadOnlyList<AmenityCategory>? categories,
        CancellationToken cancellationToken);
}
