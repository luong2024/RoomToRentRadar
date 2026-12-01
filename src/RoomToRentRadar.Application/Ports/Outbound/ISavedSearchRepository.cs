using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public enum SavedSearchCreateStatus
{
    Created = 0,
    QuotaExceeded = 1
}

/// <summary>
/// Outbound port for persisting and querying user saved searches (US07 / T07.1).
/// </summary>
public interface ISavedSearchRepository
{
    Task<SavedSearch?> GetByIdAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a saved search including records marked as Deleting (tombstone) for idempotent delete retries.
    /// </summary>
    Task<SavedSearch?> GetByIdIncludingDeletingAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedSearch>> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<int> CountByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedSearch>> GetActiveAlertSearchesAsync(
        CancellationToken cancellationToken = default);

    Task<SavedSearch> CreateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically verifies the per-user quota and creates the saved search within a single persistence transaction.
    /// Concurrent creates for the same user cannot collectively exceed maxQuota.
    /// </summary>
    Task<(SavedSearch? SavedSearch, SavedSearchCreateStatus Status)> TryCreateWithQuotaAsync(
        SavedSearch savedSearch,
        int maxQuota,
        CancellationToken cancellationToken = default);

    Task<SavedSearch> UpdateAsync(
        SavedSearch savedSearch,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(
        Guid userId,
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}
