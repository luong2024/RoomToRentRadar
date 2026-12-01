namespace RoomToRentRadar.Ports.Models.Nearby;

public sealed record NearbyCacheEntry(
    string CacheKey,
    string GeoHash,
    double RadiusKm,
    string CategoryCodes,
    string PayloadJson,
    DateTime FetchedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime StaleUntilUtc,
    string Attribution);
