namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>Configuration for the on-device SQLite offline cache database (ADR-004).</summary>
public sealed record CacheOptions(string DatabasePath)
{
    public void Validate()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(DatabasePath);
    }
}
