using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public enum FavouriteAddStatus
{
    Created = 0,
    AlreadyExists = 1,
    QuotaExceeded = 2
}

/// <summary>
/// Outbound port for persisting and querying user favourite rooms (US06 / T06.1).
/// </summary>
public interface IFavouriteRepository
{
    Task<FavouriteRoom?> GetByUserAndRoomIdAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FavouriteRoom>> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> CountByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently persists a favourite room without enforcing a quota. If an insert for the same (UserId, RoomId)
    /// already succeeded, returns the existing FavouriteRoom with WasCreated = false.
    /// </summary>
    Task<(FavouriteRoom Favourite, bool WasCreated)> AddIfNotExistsAsync(
        FavouriteRoom favourite,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically adds a new favourite within the positive per-user quota.
    /// An existing favourite is returned unchanged, even when the account is at quota.
    /// Concurrent additions using the same quota for an account cannot collectively exceed that quota.
    /// Persistence failures propagate, and a retry with the same favourite ID is idempotent.
    /// </summary>
    Task<(FavouriteRoom? Favourite, FavouriteAddStatus Status)> TryAddWithQuotaAsync(
        FavouriteRoom favourite,
        int maxQuota,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently removes a favourite room. Does not throw if the record does not exist.
    /// </summary>
    Task RemoveAsync(
        Guid userId,
        string roomId,
        CancellationToken cancellationToken = default);
}
