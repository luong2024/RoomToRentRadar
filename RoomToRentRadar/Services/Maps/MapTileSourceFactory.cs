using BruTile;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui.Tiling.Layers;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.Services.Maps;

public interface IMapTileSourceFactory
{
    /// <summary>A tile layer for one map. The layer is the map's to dispose; the pipeline behind it is shared.</summary>
    TileLayer CreateTileLayer();
}

/// <summary>ADR-014: every map downloads through one HTTP client into one disk cache.</summary>
public sealed class MapTileSourceFactory : IMapTileSourceFactory, IDisposable
{
    private readonly MapTileOptions _options;
    private readonly HttpClient _http;
    private readonly IPersistentCache<byte[]> _cache;

    public MapTileSourceFactory(MapTileOptions options, BoundedFileTileCache cache)
    {
        _options = options;
        _cache = new BruTilePersistentCacheAdapter(cache);
        _http = new HttpClient(new TileRetryHandler(new HttpClientHandler(), MapTileSettings.MaxRetryAttempts))
        {
            Timeout = options.HttpTimeout
        };
        // The tile usage policy asks every app to say who it is.
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
    }

    public TileLayer CreateTileLayer() => new(
        new HttpTileSource(
            new GlobalSphericalMercator(),
            _options.UrlTemplate,
            name: "OpenStreetMap",
            persistentCache: _cache,
            attribution: new BruTile.Attribution(_options.Attribution, _options.AttributionUrl)),
        httpClient: _http);

    public void Dispose() => _http.Dispose();

    private sealed class BruTilePersistentCacheAdapter(BoundedFileTileCache cache) : IPersistentCache<byte[]>
    {
        public void Add(TileIndex index, byte[] tile) => cache.Add(index.Level, index.Col, index.Row, tile);

        public void Remove(TileIndex index) => cache.Remove(index.Level, index.Col, index.Row);

        public byte[]? Find(TileIndex index) => cache.Find(index.Level, index.Col, index.Row);
    }
}
