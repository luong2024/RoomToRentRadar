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
    /// Idempotently marks an alert record as having its daily quota committed.
    /// </summary>
    Task MarkQuotaConsumedAsync(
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

    Task DeleteBySavedSearchIdAsync(
        Guid savedSearchId,
        CancellationToken cancellationToken = default);
}
