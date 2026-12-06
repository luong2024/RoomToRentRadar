using RoomToRentRadar.Ports.Models.Nearby;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPlacesProvider
{
    /// <summary>Stable provider code that participates in the cache key.</summary>
    string ProviderKey { get; }

    /// <summary>Attribution shown wherever this provider's place data is displayed.</summary>
    string Attribution { get; }

    /// <summary>Returns <c>null</c> when the provider is unavailable, rate limited or misconfigured.</summary>
    Task<PlacesSearchResult?> SearchAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken);
}
