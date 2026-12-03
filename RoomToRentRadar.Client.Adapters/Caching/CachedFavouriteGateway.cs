using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Caches the first page of student favourites per campus in SQLite (24h expiry, ADR-004).
/// Network failures always propagate so PageModels can display offline indicators cleanly.
/// </summary>
public sealed class CachedFavouriteGateway : IFavouriteGateway, ICachedFavouritesReader
{
    private readonly IFavouriteGateway _inner;
    private readonly ICacheStore _cacheStore;

    public CachedFavouriteGateway(IFavouriteGateway inner, ICacheStore cacheStore)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
    }

    public async Task<PagedResult<FavouriteDto>> ListMyFavouritesAsync(
        string? campusId = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var generation = _cacheStore.Generation;
        var page = await _inner.ListMyFavouritesAsync(campusId, pageNumber, pageSize, ct);

        if (pageNumber == 1 && pageSize > 1)
        {
            await _cacheStore.SetFavouritesAsync(campusId ?? string.Empty, page.Items, generation, ct);
        }

        return page;
    }

    public Task AddFavouriteAsync(string roomId, CancellationToken ct = default)
        => _inner.AddFavouriteAsync(roomId, ct);

    public Task RemoveFavouriteAsync(string roomId, CancellationToken ct = default)
        => _inner.RemoveFavouriteAsync(roomId, ct);

    public Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> PeekFavouritesAsync(
        string campusId,
        CancellationToken cancellationToken = default)
        => _cacheStore.GetFavouritesAsync(campusId, cancellationToken);
}
