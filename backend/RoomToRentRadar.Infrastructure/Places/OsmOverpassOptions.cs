namespace RoomToRentRadar.Infrastructure.Places;

/// <summary>Connection settings for the OpenStreetMap Overpass adapter (bound to the NearbyPlaces section).</summary>
public sealed class OsmOverpassOptions
{
    public const string DefaultBaseUrl = "https://maps.mail.ru/osm/tools/overpass/api/interpreter";

    /// <summary>Keyless OpenStreetMap Overpass endpoint used when the OSM provider is selected.</summary>
    public string OverpassApiBaseUrl { get; set; } = DefaultBaseUrl;
}
