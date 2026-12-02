using System.Globalization;
using System.Runtime.CompilerServices;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>SQLite persistence for saved search alert logs (<c>docs/erd.md</c> §4.11, BR-ALR-04..05).</summary>
public sealed class SqliteAlertLogRepository : IAlertLogRepository
{
    private static readonly ConditionalWeakTable<SqliteDbContext, SemaphoreSlim> ReserveGates = new();
    private readonly SqliteDbContext _dbContext;

    public SqliteAlertLogRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<AlertReservationResult> TryReserveAsync(
        string savedSearchId,
        string roomId,
        bool canAttemptPush,
        int maxDailyPushes,
        string localDate,
        DateTime createdAtUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(localDate);
        ArgumentOutOfRangeException.ThrowIfNegative(maxDailyPushes);

        // Serialize shared in-memory connections across DI scopes while keeping SQL atomic for file-backed DBs.
        var reserveGate = ReserveGates.GetValue(_dbContext, static _ => new SemaphoreSlim(1, 1));
        await reserveGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var lease = SqliteConnectionLease.Acquire(_dbContext);
            await using var cmd = lease.CreateCommand();
            cmd.CommandText = """
                INSERT INTO SavedSearchAlertLogs (SavedSearchId, RoomId, WasPushed, LocalDate, CreatedAtUtc)
                SELECT
                    @savedSearchId,
                    @roomId,
                    CASE
                        WHEN @canAttemptPush = 1 AND (
                            SELECT COUNT(1)
                            FROM SavedSearchAlertLogs
                            WHERE SavedSearchId = @savedSearchId
                              AND LocalDate = @localDate
                              AND WasPushed = 1
                        ) < @maxDailyPushes THEN 1
                        ELSE 0
                    END,
                    @localDate,
                    @createdAtUtc
                ON CONFLICT(SavedSearchId, RoomId) DO NOTHING
                RETURNING WasPushed;
                """;
            cmd.Parameters.AddWithValue("@savedSearchId", savedSearchId);
            cmd.Parameters.AddWithValue("@roomId", roomId);
            cmd.Parameters.AddWithValue("@canAttemptPush", canAttemptPush ? 1 : 0);
            cmd.Parameters.AddWithValue("@maxDailyPushes", maxDailyPushes);
            cmd.Parameters.AddWithValue("@localDate", localDate);
            cmd.Parameters.AddWithValue("@createdAtUtc", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));

            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return new AlertReservationResult(Reserved: false, WillPush: false);
            }

            return new AlertReservationResult(Reserved: true, WillPush: reader.GetInt32(0) != 0);
        }
        finally
        {
            reserveGate.Release();
        }
    }

    public async Task<int> CountPushedTodayAsync(
        string savedSearchId,
        string localDate,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(localDate);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(1)
            FROM SavedSearchAlertLogs
            WHERE SavedSearchId = @savedSearchId
              AND LocalDate = @localDate
              AND WasPushed = 1;
            """;
        cmd.Parameters.AddWithValue("@savedSearchId", savedSearchId);
        cmd.Parameters.AddWithValue("@localDate", localDate);

        var scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    public async Task UpdateWasPushedAsync(
        string savedSearchId,
        string roomId,
        bool wasPushed,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(savedSearchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE SavedSearchAlertLogs
            SET WasPushed = @wasPushed
            WHERE SavedSearchId = @savedSearchId AND RoomId = @roomId;
            """;
        cmd.Parameters.AddWithValue("@wasPushed", wasPushed ? 1 : 0);
        cmd.Parameters.AddWithValue("@savedSearchId", savedSearchId);
        cmd.Parameters.AddWithValue("@roomId", roomId);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
