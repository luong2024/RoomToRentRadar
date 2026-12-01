using RoomToRentRadar.Ports.Models.Places;

namespace RoomToRentRadar.Ports.Outbound.Services;

/// <summary>
/// Outbound port for the nearby-places provider. All provider calls happen in
/// the backend adapter; the mobile app never talks to the provider (AC7).
/// </summary>
public interface IPlacesProvider
{
    /// <summary>Attribution text that must accompany the provider's data (AC8).</summary>
    string Attribution { get; }

    /// <summary>Stable provider identifier stored with cached payloads.</summary>
    string ProviderName { get; }

    /// <summary>
    /// One Nearby Search request for a single amenity group. Implementations
    /// throw when the provider errors, times out, rate-limits or returns invalid
    /// data; the use case turns that into the cache/stale fallback (AC5).
    /// </summary>
    Task<IReadOnlyList<PlaceResult>> SearchNearbyAsync(
        PlacesSearchRequest request,
        CancellationToken cancellationToken);
}
