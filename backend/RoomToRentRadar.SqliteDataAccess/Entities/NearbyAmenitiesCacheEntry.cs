namespace RoomToRentRadar.SqliteDataAccess.Entities;

/// <summary>
/// Persistence-only cache of places-provider results. This is infrastructure state,
/// not a domain entity, so it lives in the SQLite adapter instead of Domain.
/// </summary>
public sealed class NearbyAmenitiesCacheEntry
{
    public string CacheKey { get; set; } = "";
    public string GeoHash { get; set; } = "";
    public double RadiusKm { get; set; }
    public string CategoryCodes { get; set; } = "";
    public string PayloadJson { get; set; } = "";
    public DateTime FetchedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime StaleUntilUtc { get; set; }
    public string Attribution { get; set; } = "";
}
