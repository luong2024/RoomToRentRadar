namespace RoomToRentRadar.Services.Maps.Core;

/// <summary>
/// ADR-006: the one place that knows where map tiles come from and the rules for fetching them
/// (OpenStreetMap tile usage policy). Change the address here to move to another provider.
/// </summary>
public static class MapTileSettings
{
    public const string UrlTemplate = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    /// <summary>The policy asks every app to identify itself; library defaults may be blocked.</summary>
    public const string UserAgent = "RoomToRentRadar/1.0";

    public const string Attribution = "© OpenStreetMap contributors";

    public const string AttributionUrl = "https://www.openstreetmap.org/copyright";

    /// <summary>The credit shown with a route (ADR-007).</summary>
    public const string RouteAttribution =
        "© openrouteservice.org by HeiGIT | Map data © OpenStreetMap contributors";

    public const string CacheFolder = "map-tiles";

    public static readonly TimeSpan CacheAge = TimeSpan.FromDays(7);
}
