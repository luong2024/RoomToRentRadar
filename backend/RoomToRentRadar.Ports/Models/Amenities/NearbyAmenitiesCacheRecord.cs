namespace RoomToRentRadar.Ports.Models.Amenities;

public sealed record NearbyAmenitiesCacheRecord(
    string Key,
    string PayloadJson,
    DateTime FetchedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime StaleUntilUtc);
