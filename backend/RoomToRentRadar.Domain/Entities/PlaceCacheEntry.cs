namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// SQLite cache row for provider amenity responses (US16 AC4). Only fields the
/// provider's caching terms allow are stored, together with the attribution.
/// </summary>
public sealed class PlaceCacheEntry
{
    public string CacheKey { get; set; } = string.Empty;
    public string Cell { get; set; } = string.Empty;
    public int RadiusMeters { get; set; }
    public string TypesHash { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string Attribution { get; set; } = string.Empty;
    public string ProviderId { get; set; } = string.Empty;
    public DateTime FetchedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}
