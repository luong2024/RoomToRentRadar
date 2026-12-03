namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Result of an atomic alert reservation and daily-cap check (<c>BR-ALR-04..05</c>).</summary>
public sealed record AlertReservationResult(bool Reserved, bool WillPush);

/// <summary>
/// Idempotency and daily push quota log for saved search alerts (<c>docs/erd.md</c> §4.11, BR-ALR-04..05).
/// </summary>
public interface IAlertLogRepository
{
    /// <summary>
    /// Atomically enforces <paramref name="maxDailyPushes"/> and reserves <c>(savedSearchId, roomId)</c>.
    /// Returns <c>Reserved = false</c> if already alerted; otherwise <c>WillPush</c> indicates whether push is allowed.
    /// </summary>
    Task<AlertReservationResult> TryReserveAsync(
        string savedSearchId,
        string roomId,
        bool canAttemptPush,
        int maxDailyPushes,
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
