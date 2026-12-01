namespace RoomToRentRadar.Domain.Entities;

public sealed class NearbyAmenitiesCacheEntry
{
    public string Key { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime FetchedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime StaleUntilUtc { get; set; }
}
