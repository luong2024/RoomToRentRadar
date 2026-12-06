namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>
/// Single source of truth for provider selection: <c>auto</c> resolves to Google when a
/// Places API key is configured, otherwise to OpenStreetMap. An explicit provider wins
/// regardless of the key.
/// </summary>
public static class PlacesProviderSelector
{
    public const string GoogleProviderKey = "google";
    public const string OsmProviderKey = "osm";

    public static bool UsesGoogleProvider(string? provider, string? placesApiKey)
        => provider?.Trim().ToLowerInvariant() switch
        {
            GoogleProviderKey => true,
            OsmProviderKey => false,
            _ => !string.IsNullOrWhiteSpace(placesApiKey)
        };

    public static string ProviderKey(bool usesGoogleProvider)
        => usesGoogleProvider ? GoogleProviderKey : OsmProviderKey;
}
