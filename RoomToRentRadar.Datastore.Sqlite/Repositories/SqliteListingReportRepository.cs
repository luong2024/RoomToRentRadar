using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence and moderation-queue projection for <see cref="ListingReport"/>
/// (T12.1 / US12, erd.md §4.14, BR-RPT-01..05).
/// </summary>
public sealed class SqliteListingReportRepository : IListingReportRepository
{
    private const int SqliteConstraintErrorCode = 19;
    private const int SqliteConstraintUniqueExtendedCode = 2067;

    private const string HighPriorityExpression = """
        CASE
            WHEN lr.Status = 'Open' AND (
                SELECT COUNT(DISTINCT lr2.ReporterUserId)
                FROM ListingReports lr2
                WHERE lr2.RoomId = lr.RoomId
                  AND lr2.Status = 'Open'
                  AND lr2.Reason = 'Scam'
            ) >= 3 THEN 1
            ELSE 0
        END
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteListingReportRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<ListingReport?> GetByIdAsync(string reportId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id, RoomId, ReporterUserId, Reason, Note, Status,
                   ResolvedByUserId, ResolutionNote, CreatedAtUtc, ResolvedAtUtc, Version
            FROM ListingReports
            WHERE Id = @id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", reportId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return MapAggregate(reader);
    }

    public async Task<bool> HasOpenReportAsync(string roomId, string reporterUserId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reporterUserId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT 1
            FROM ListingReports
            WHERE RoomId = @roomId
              AND ReporterUserId = @reporterUserId
              AND Status = 'Open'
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@roomId", roomId.Trim());
        cmd.Parameters.AddWithValue("@reporterUserId", reporterUserId.Trim());

        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    public async Task<int> CountByReporterInWindowAsync(
        string reporterUserId,
        DateTime startUtcInclusive,
        DateTime endUtcExclusive,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reporterUserId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(1)
            FROM ListingReports
            WHERE ReporterUserId = @reporterUserId
              AND CreatedAtUtc >= @startUtc
              AND CreatedAtUtc < @endUtc;
            """;
        cmd.Parameters.AddWithValue("@reporterUserId", reporterUserId.Trim());
        cmd.Parameters.AddWithValue("@startUtc", FormatUtc(startUtcInclusive));
        cmd.Parameters.AddWithValue("@endUtc", FormatUtc(endUtcExclusive));

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    public async Task AddAsync(ListingReport report, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(report);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (
                Id, RoomId, ReporterUserId, Reason, Note, Status,
                ResolvedByUserId, ResolutionNote, CreatedAtUtc, ResolvedAtUtc, Version
            ) VALUES (
                @id, @roomId, @reporterUserId, @reason, @note, @status,
                @resolvedByUserId, @resolutionNote, @createdAtUtc, @resolvedAtUtc, @version
            );
            """;
        BindParameters(cmd, report);

        try
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteConstraintErrorCode
            && ex.SqliteExtendedErrorCode == SqliteConstraintUniqueExtendedCode
            && ex.Message.Contains("ListingReports.RoomId", StringComparison.OrdinalIgnoreCase))
        {
            // BR-RPT-02: partial unique index UX_ListingReports_Open_Room_Reporter catches concurrent duplicate opens.
            throw new AlreadyReportedException();
        }
    }

    public async Task UpdateAsync(ListingReport report, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(report);

        var expectedVersion = report.Version;
        var nextVersion = expectedVersion + 1;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE ListingReports
            SET Status = @status,
                ResolvedByUserId = @resolvedByUserId,
                ResolutionNote = @resolutionNote,
                ResolvedAtUtc = @resolvedAtUtc,
                Version = @nextVersion
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", report.Id);
        cmd.Parameters.AddWithValue("@status", report.Status.ToString());
        cmd.Parameters.AddWithValue("@resolvedByUserId", (object?)report.ResolvedByUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@resolutionNote", (object?)report.ResolutionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@resolvedAtUtc", report.ResolvedAtUtc.HasValue ? FormatUtc(report.ResolvedAtUtc.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("@nextVersion", nextVersion);
        cmd.Parameters.AddWithValue("@expectedVersion", expectedVersion);

        var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException(
                $"Listing report '{report.Id}' was modified concurrently or no longer exists.");
        }

        report.AdvanceVersion();
    }

    public async Task<PagedReportRows> ListQueueAsync(
        ReportStatus? status,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new DomainValidationException(
                $"Report status '{(int)status.Value}' is not valid.",
                "VALIDATION_FAILED");
        }

        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await ReadTotalCountAsync(lease, status, ct).ConfigureAwait(false);
        var items = await ReadQueuePageAsync(lease, status, effectivePageSize, offset, ct).ConfigureAwait(false);

        return new PagedReportRows(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<ReportQueueRow?> GetDetailRowByIdAsync(string reportId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT lr.Id, lr.RoomId, COALESCE(r.Title, '') AS RoomTitle, r.Status AS RoomStatus,
                   lr.ReporterUserId, COALESCE(u.FullName, '') AS ReporterName,
                   lr.Reason, lr.Note, lr.Status,
                   ({HighPriorityExpression}) AS IsHighPriority,
                   lr.CreatedAtUtc, lr.ResolvedAtUtc, lr.ResolutionNote
            FROM ListingReports lr
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users u ON u.Id = lr.ReporterUserId
            WHERE lr.Id = @id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", reportId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return null;
        }

        return MapQueueRow(reader);
    }

    // ----------------------------------------------------------------- helpers

    private static async Task<int> ReadTotalCountAsync(
        SqliteConnectionLease lease,
        ReportStatus? status,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        if (status.HasValue)
        {
            cmd.CommandText = "SELECT COUNT(1) FROM ListingReports lr WHERE lr.Status = @status;";
            cmd.Parameters.AddWithValue("@status", status.Value.ToString());
        }
        else
        {
            cmd.CommandText = "SELECT COUNT(1) FROM ListingReports lr;";
        }

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<ReportQueueRow>> ReadQueuePageAsync(
        SqliteConnectionLease lease,
        ReportStatus? status,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();

        var whereClause = status.HasValue ? "WHERE lr.Status = @status" : string.Empty;
        if (status.HasValue)
        {
            cmd.Parameters.AddWithValue("@status", status.Value.ToString());
        }

        // BR-RPT-05 / UC-42: Open & unfiltered queues sort High Priority first, then oldest first (FIFO);
        // resolved queues (Dismissed / ActionTaken) sort newest resolved first.
        var orderBy = status is ReportStatus.Dismissed or ReportStatus.ActionTaken
            ? "lr.ResolvedAtUtc DESC, lr.Id ASC"
            : "IsHighPriority DESC, lr.CreatedAtUtc ASC, lr.Id ASC";

        cmd.CommandText = $"""
            SELECT lr.Id, lr.RoomId, COALESCE(r.Title, '') AS RoomTitle, r.Status AS RoomStatus,
                   lr.ReporterUserId, COALESCE(u.FullName, '') AS ReporterName,
                   lr.Reason, lr.Note, lr.Status,
                   ({HighPriorityExpression}) AS IsHighPriority,
                   lr.CreatedAtUtc, lr.ResolvedAtUtc, lr.ResolutionNote
            FROM ListingReports lr
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users u ON u.Id = lr.ReporterUserId
            {whereClause}
            ORDER BY {orderBy}
            LIMIT @pageSize OFFSET @offset;
            """;
        cmd.Parameters.AddWithValue("@pageSize", pageSize);
        cmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<ReportQueueRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(MapQueueRow(reader));
        }

        return items;
    }

    private static void BindParameters(SqliteCommand cmd, ListingReport report)
    {
        cmd.Parameters.AddWithValue("@id", report.Id);
        cmd.Parameters.AddWithValue("@roomId", report.RoomId);
        cmd.Parameters.AddWithValue("@reporterUserId", report.ReporterUserId);
        cmd.Parameters.AddWithValue("@reason", report.Reason.ToString());
        cmd.Parameters.AddWithValue("@note", (object?)report.Note ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", report.Status.ToString());
        cmd.Parameters.AddWithValue("@resolvedByUserId", (object?)report.ResolvedByUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@resolutionNote", (object?)report.ResolutionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(report.CreatedAtUtc));
        cmd.Parameters.AddWithValue("@resolvedAtUtc", report.ResolvedAtUtc.HasValue ? FormatUtc(report.ResolvedAtUtc.Value) : DBNull.Value);
        cmd.Parameters.AddWithValue("@version", report.Version);
    }

    private static ListingReport MapAggregate(SqliteDataReader reader) =>
        ListingReport.Reconstitute(
            id: reader.GetString(0),
            roomId: reader.GetString(1),
            reporterUserId: reader.GetString(2),
            reason: Enum.Parse<ReportReason>(reader.GetString(3), ignoreCase: false),
            note: reader.IsDBNull(4) ? null : reader.GetString(4),
            status: Enum.Parse<ReportStatus>(reader.GetString(5), ignoreCase: false),
            resolvedByUserId: reader.IsDBNull(6) ? null : reader.GetString(6),
            resolutionNote: reader.IsDBNull(7) ? null : reader.GetString(7),
            createdAtUtc: ParseUtc(reader.GetString(8)),
            resolvedAtUtc: reader.IsDBNull(9) ? null : ParseUtc(reader.GetString(9)),
            version: reader.GetInt32(10));

    private static ReportQueueRow MapQueueRow(SqliteDataReader reader)
    {
        ListingStatus? roomStatus = null;
        if (!reader.IsDBNull(3)
            && Enum.TryParse<ListingStatus>(reader.GetString(3), ignoreCase: false, out var parsed)
            && Enum.IsDefined(parsed))
        {
            roomStatus = parsed;
        }

        return new ReportQueueRow(
            Id: reader.GetString(0),
            RoomId: reader.GetString(1),
            RoomTitle: reader.GetString(2),
            RoomStatus: roomStatus,
            ReporterId: reader.GetString(4),
            ReporterName: reader.GetString(5),
            Reason: Enum.Parse<ReportReason>(reader.GetString(6), ignoreCase: false),
            Note: reader.IsDBNull(7) ? null : reader.GetString(7),
            Status: Enum.Parse<ReportStatus>(reader.GetString(8), ignoreCase: false),
            IsHighPriority: reader.GetInt64(9) != 0,
            CreatedAtUtc: ParseUtc(reader.GetString(10)),
            ResolvedAtUtc: reader.IsDBNull(11) ? null : ParseUtc(reader.GetString(11)),
            ResolutionNote: reader.IsDBNull(12) ? null : reader.GetString(12));
    }

    private static string FormatUtc(DateTime utc)
    {
        var normalized = utc.Kind switch
        {
            DateTimeKind.Utc => utc,
            DateTimeKind.Local => utc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
        };
        return normalized.ToString("O", CultureInfo.InvariantCulture);
    }

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
