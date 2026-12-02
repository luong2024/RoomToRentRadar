namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Idempotency and daily push quota log for saved search alerts (<c>docs/erd.md</c> §4.11, BR-ALR-04..05).
/// </summary>
public interface IAlertLogRepository
{
    /// <summary>
    /// Atomically reserves the <c>(savedSearchId, roomId)</c> key via <c>INSERT OR IGNORE</c>.
    /// Returns <c>true</c> if inserted by this caller, or <c>false</c> if already alerted.
    /// </summary>
    Task<bool> TryReserveAsync(
        string savedSearchId,
        string roomId,
        bool wasPushed,
        string localDate,
        DateTime createdAtUtc,
        CancellationToken ct = default);

    Task<int> CountPushedTodayAsync(
        string savedSearchId,
        string localDate,
        CancellationToken ct = default);

    Task UpdateWasPushedAsync(
        string savedSearchId,
        string roomId,
        bool wasPushed,
        CancellationToken ct = default);
}
