using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Ports.Inbound;

public interface INearbyAmenitiesUseCase
{
    Task<UseCaseResult<NearbyAmenitiesDto>> GetNearbyAmenitiesAsync(
        Guid listingId,
        CancellationToken cancellationToken);
}
