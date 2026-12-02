namespace RoomToRentRadar.Ports.Models.Nearby;

public sealed class NearbyOptions
{
    public const string SectionName = "NearbyPlaces";

    public string? PlacesApiKey { get; set; }

    /// <summary>Override to point the Places provider at a local stub during QA.</summary>
    public string PlacesApiBaseUrl { get; set; } = "https://places.googleapis.com/";

    /// <summary>
    /// Provider selection: <c>auto</c> (Google when a key is configured, otherwise OpenStreetMap),
    /// <c>google</c> or <c>osm</c>. Empty or unknown values behave like <c>auto</c>.
    /// </summary>
    public string Provider { get; set; } = "auto";

    /// <summary>Keyless OpenStreetMap Overpass endpoint used when the OSM provider is selected.</summary>
    public string OverpassApiBaseUrl { get; set; } = "https://maps.mail.ru/osm/tools/overpass/api/interpreter";

    /// <summary>OpenStreetMap requires attribution wherever OSM-derived place data is shown.</summary>
    public string OsmAttribution { get; set; } = "© OpenStreetMap contributors";

    /// <summary>Google Places terms allow place data to be cached for at most 30 days.</summary>
    public int CacheTtlDays { get; set; } = 30;

    public int StaleGraceHours { get; set; } = 24;

    public int RateLimitPerMinute { get; set; } = 30;

    public int DailyCallBudget { get; set; } = 500;

    public string Attribution { get; set; } = "Powered by Google";

    public bool UsesGoogleProvider => NormalizedProvider switch
    {
        "google" => true,
        "osm" => false,
        _ => !string.IsNullOrWhiteSpace(PlacesApiKey)
    };

    /// <summary>Stable provider code that participates in the cache key.</summary>
    public string ProviderKey => UsesGoogleProvider ? "google" : "osm";

    public string ResolvedAttribution => UsesGoogleProvider ? Attribution : OsmAttribution;

    private string NormalizedProvider => Provider?.Trim().ToLowerInvariant() ?? string.Empty;
}
