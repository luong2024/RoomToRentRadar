using RoomToRentRadar.Ports.Contracts.Responses.Favourites;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

/// <summary>
/// Cache-only reader exposing the stored first page of favourites per campus for immediate UI rendering (ADR-004).
/// </summary>
public interface ICachedFavouritesReader
{
    Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> PeekFavouritesAsync(
        string campusId,
        CancellationToken cancellationToken = default);
}
