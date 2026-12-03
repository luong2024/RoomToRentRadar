using Microsoft.Extensions.Logging;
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
    private readonly ILogger<CachedFavouriteGateway>? _logger;

    public CachedFavouriteGateway(
        IFavouriteGateway inner,
        ICacheStore cacheStore,
        ILogger<CachedFavouriteGateway>? logger = null)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _cacheStore = cacheStore ?? throw new ArgumentNullException(nameof(cacheStore));
        _logger = logger;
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

    public async Task RemoveFavouriteAsync(string roomId, CancellationToken ct = default)
    {
        var generation = _cacheStore.Generation;
        await _inner.RemoveFavouriteAsync(roomId, ct);
        try
        {
            await _cacheStore.RemoveFavouriteAsync(roomId.Trim(), generation, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to prune room {RoomId} from offline favourites cache.", roomId);
        }
    }

    public Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> PeekFavouritesAsync(
        string campusId,
        CancellationToken cancellationToken = default)
        => _cacheStore.GetFavouritesAsync(campusId, cancellationToken);
}
