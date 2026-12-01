namespace RoomToRentRadar.Ports.Models.Places;

/// <summary>
/// A cached provider response. The key is the rounded geohash cell plus the
/// group radius and the hash of the requested type set (AC4). Payloads are JSON
/// of <see cref="PlaceResult"/> and only contain fields the provider's terms
/// allow to cache; <see cref="Attribution"/> travels with the payload.
/// </summary>
public sealed record PlacesCacheRecord(
    string CacheKey,
    string Cell,
    int RadiusMeters,
    string TypesHash,
    string PayloadJson,
    string Attribution,
    string ProviderId,
    DateTime FetchedAt,
    DateTime ExpiresAt);
