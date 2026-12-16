namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>
/// ADR-006: the one place that knows where map tiles come from and the rules for fetching them
/// (OpenStreetMap tile usage policy). Change the address here to move to another provider.
/// </summary>
public static class MapTileSettings
{
    public const string UrlTemplate = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>The policy asks every app to identify itself; library defaults may be blocked.</summary>
    public const string UserAgent =
        "RoomToRentRadar/1.0 (ICTU Student Project; +https://github.com/luong2024/RoomToRentRadar)";

    public const string Attribution = "© OpenStreetMap contributors";

    public const string AttributionUrl = "https://www.openstreetmap.org/copyright";

    /// <summary>The credit shown with a route (ADR-007).</summary>
    public const string RouteAttribution =
        "© openrouteservice.org by HeiGIT | Map data © OpenStreetMap contributors";

    public const string CacheFolder = "map-tiles";

    public const long MaxCacheBytes = 50 * 1024 * 1024;

    /// <summary>How often a tile that failed for a passing reason is asked for again.</summary>
    public const int MaxRetryAttempts = 2;

    public static readonly TimeSpan CacheAge = TimeSpan.FromDays(7);

    public static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(15);
}

/// <summary>The settings the shared tile pipeline runs with (ADR-014).</summary>
public sealed record MapTileOptions(
    string UrlTemplate,
    string UserAgent,
    string Attribution,
    string AttributionUrl,
    string RouteAttribution,
    string CacheDirectory,
    TimeSpan CacheAge,
    long MaxCacheBytes,
    TimeSpan HttpTimeout)
{
    public static MapTileOptions ForAppCache(string appCacheDirectory) => new(
        MapTileSettings.UrlTemplate,
        MapTileSettings.UserAgent,
        MapTileSettings.Attribution,
        MapTileSettings.AttributionUrl,
        MapTileSettings.RouteAttribution,
        Path.Combine(appCacheDirectory, MapTileSettings.CacheFolder),
        MapTileSettings.CacheAge,
        MapTileSettings.MaxCacheBytes,
        MapTileSettings.HttpTimeout);
}
