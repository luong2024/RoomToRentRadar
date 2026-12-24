using Refit;

namespace RoomToRentRadar.Services;

// Pending the shared DTO contract from T18.1; keep this adapter isolated.
public sealed record MapPlace(string Id, string Name, string Category, double Latitude, double Longitude);

public sealed class MapPlacesResponse
{
    public List<MapPlace> Campuses { get; set; } = [];
    public List<MapPlace> Pois { get; set; } = [];
}

public interface IMapPlacesApiService
{
    [Get("/api/v1/map/places")]
    Task<MapPlacesResponse> GetPlacesAsync(CancellationToken cancellationToken = default);
}
