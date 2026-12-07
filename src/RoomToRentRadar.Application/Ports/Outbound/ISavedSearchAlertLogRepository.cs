using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for deduplicating and tracking generated saved-search alerts (US07 / T07.1 -> T07.2).
/// </summary>
public interface ISavedSearchAlertLogRepository
{
    Task<bool> ExistsAsync(
        Guid savedSearchId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<SavedSearchAlertRecord?> GetByIdAsync(
        Guid savedSearchId,
        string roomId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently creates a pending alert record for (SavedSearchId, RoomId).
    /// Returns false if an alert record for the same pair already exists.
    /// </summary>
    Task<bool> TryCreatePendingAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically reserves a (SavedSearchId, RoomId) alert slot before consuming daily quota.
    /// Returns false if a record for the same pair already exists.
    /// </summary>
    Task<bool> TryReserveAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Conditionally marks an unfinalized alert reservation as having its daily quota committed using optimistic concurrency (ETag).
    /// Returns true only for the single worker that wins the false -> true transition; returns false if already finalized,
    /// modified concurrently, or deleted.
    /// </summary>
    Task<bool> TryMarkQuotaConsumedAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Idempotently deletes a specific alert record (e.g., compensating an unconsumed reservation).
    /// </summary>
    Task DeleteRecordAsync(
        Guid savedSearchId,
        string alertRecordId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedSearchAlertRecord>> GetBySavedSearchIdAsync(
        Guid savedSearchId,
        CancellationToken cancellationToken = default);

    Task UpdateStatusAsync(
        SavedSearchAlertRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Queries quota-consumed alert records for a specific room that still need dispatch recovery.
    /// </summary>
    Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableByRoomIdAsync(
        string roomId,
        bool includeSimulated,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(Array.Empty<SavedSearchAlertRecord>());

    /// <summary>
    /// Queries a batch of quota-consumed recoverable alert records across ALL rooms (independent of room lookback).
    /// </summary>
    Task<IReadOnlyList<SavedSearchAlertRecord>> GetRecoverableBatchAsync(
        bool includeSimulated,
        DateTimeOffset nowUtc,
        DateTimeOffset staleClaimBeforeUtc,
        int maxBatchSize = 50,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<SavedSearchAlertRecord>>(Array.Empty<SavedSearchAlertRecord>());

    /// <summary>
    /// Atomically claims an alert record for dispatch ONLY if its current state is eligible
    /// (Pending, Simulated when includeSimulated, expired Dispatching lease, or due transient Failed)
    /// protected by optimistic concurrency (ETag) on the same record version.
    /// </summary>
    Task<bool> TryClaimForDispatchAsync(
        SavedSearchAlertRecord record,
        DateTimeOffset claimedAtUtc,
        DateTimeOffset staleClaimBeforeUtc,
        bool includeSimulated,
        CancellationToken cancellationToken = default)
    {
        if (!record.CanClaimForDispatch(claimedAtUtc, staleClaimBeforeUtc, includeSimulated))
        {
            return Task.FromResult(false);
        }

        record.MarkDispatching(claimedAtUtc);
        return Task.FromResult(true);
    }

    Task DeleteBySavedSearchIdAsync(
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}
