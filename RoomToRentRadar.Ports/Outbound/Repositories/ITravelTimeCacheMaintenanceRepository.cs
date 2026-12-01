namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Segregated maintenance port for pruning expired travel time cache entries (ERD §4.15, ISP).
/// Consumed by background housekeeping without polluting runtime read/write use cases.
/// </summary>
public interface ITravelTimeCacheMaintenanceRepository
{
    Task<int> PruneExpiredAsync(
        DateTime expiresBeforeUtc,
        CancellationToken ct = default);
}
