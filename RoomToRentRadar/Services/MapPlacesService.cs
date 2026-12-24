using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services;

public sealed record MapPlacesResult(IReadOnlyList<MapPlace> Items, bool IsFromLiveApi);

public sealed class MapPlacesService(IMapPlacesApiService api, ICommuteService commute, ILogger<MapPlacesService> logger)
{
    public async Task<MapPlacesResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await api.GetPlacesAsync(cancellationToken);
            var items = response.Campuses.Select(p => p with { Category = "campus" })
                .Concat(response.Pois.Select(p => p with { Category = p.Category ?? "poi" }))
                .Where(p => !string.IsNullOrWhiteSpace(p.Name) && double.IsFinite(p.Latitude) && double.IsFinite(p.Longitude)
                    && p.Latitude is >= -90 and <= 90 && p.Longitude is >= -180 and <= 180
                    && (p.Latitude != 0 || p.Longitude != 0)).ToArray();
            if (items.Length > 0) return new MapPlacesResult(items, true);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Map places API is unavailable.");
        }

        return new MapPlacesResult(commute.GetCampusDestinations().Select(c =>
            new MapPlace(c.CampusId, c.CampusName, "campus", c.Latitude, c.Longitude)).ToArray(), false);
    }
}
