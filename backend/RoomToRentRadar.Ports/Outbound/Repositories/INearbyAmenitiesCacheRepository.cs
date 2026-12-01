using RoomToRentRadar.Ports.Models.Amenities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface INearbyAmenitiesCacheRepository
{
    Task<NearbyAmenitiesCacheRecord?> FindAsync(string key, CancellationToken cancellationToken);

    Task UpsertAsync(NearbyAmenitiesCacheRecord record, CancellationToken cancellationToken);
}
