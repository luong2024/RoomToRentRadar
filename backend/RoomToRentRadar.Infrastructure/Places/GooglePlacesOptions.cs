namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>Connection settings for the Google Places adapter (bound to the NearbyPlaces section).</summary>
public sealed class GooglePlacesOptions
{
    public const string DefaultBaseUrl = "https://places.googleapis.com/";

    public string? PlacesApiKey { get; set; }

    /// <summary>Override to point the Places provider at a local stub during QA.</summary>
    public string PlacesApiBaseUrl { get; set; } = DefaultBaseUrl;
}
