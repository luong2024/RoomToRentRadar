namespace RoomToRentRadar.Ports.Models.Nearby;

/// <summary>
/// Cross-provider nearby-amenities settings. Provider-specific connection settings
/// (URLs, keys) live in the Infrastructure adapters that use them.
/// </summary>
public sealed class NearbyOptions
{
    public const string SectionName = "NearbyPlaces";

    /// <summary>
    /// Provider selection: <c>auto</c> (Google when a key is configured, otherwise OpenStreetMap),
    /// <c>google</c> or <c>osm</c>. Empty or unknown values behave like <c>auto</c>.
    /// </summary>
    public string Provider { get; set; } = "auto";

    /// <summary>Google Places terms allow place data to be cached for at most 30 days.</summary>
    public int CacheTtlDays { get; set; } = 30;

    public int StaleGraceHours { get; set; } = 24;

    public int RateLimitPerMinute { get; set; } = 30;

    public int DailyCallBudget { get; set; } = 500;

    public string Attribution { get; set; } = "Powered by Google";

    /// <summary>OpenStreetMap requires attribution wherever OSM-derived place data is shown.</summary>
    public string OsmAttribution { get; set; } = "© OpenStreetMap contributors";
}
