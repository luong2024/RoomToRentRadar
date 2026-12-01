using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPlacesProvider
{
    /// <summary>Returns <c>null</c> when the provider is unavailable, rate limited or misconfigured.</summary>
    Task<PlacesSearchResult?> SearchAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken);
}
