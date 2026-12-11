using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence and moderation-queue / reporter-history projection for <see cref="ListingReport"/>
/// (T12.1 / US12, T18.1 / US18, erd.md §4.14, BR-RPT-01..08).
/// </summary>
public sealed class SqliteListingReportRepository : IListingReportRepository
{
    private const int SqliteConstraintErrorCode = 19;
    private const int SqliteConstraintUniqueExtendedCode = 2067;

    private const string HighPriorityExpression = """
        CASE
            WHEN lr.Status = 'Open' AND lr.TargetType = 'Listing' AND (
                SELECT COUNT(DISTINCT lr2.ReporterUserId)
                FROM ListingReports lr2
                WHERE lr2.TargetType = 'Listing'
                  AND lr2.RoomId = lr.RoomId
                  AND lr2.Status = 'Open'
                  AND lr2.Reason = 'Scam'
            ) >= 3 THEN 1
            WHEN lr.Status = 'Open' AND lr.TargetType = 'User' AND (
                SELECT COUNT(DISTINCT lr2.ReporterUserId)
                FROM ListingReports lr2
                WHERE lr2.TargetType = 'User'
                  AND lr2.TargetUserId = lr.TargetUserId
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
            SELECT Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status,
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
            WHERE TargetType = 'Listing'
              AND RoomId = @roomId
              AND ReporterUserId = @reporterUserId
              AND Status = 'Open'
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@roomId", roomId.Trim());
        cmd.Parameters.AddWithValue("@reporterUserId", reporterUserId.Trim());

        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    public async Task<bool> HasOpenUserReportAsync(string targetUserId, string reporterUserId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetUserId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reporterUserId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT 1
            FROM ListingReports
            WHERE TargetType = 'User'
              AND TargetUserId = @targetUserId
              AND ReporterUserId = @reporterUserId
              AND Status = 'Open'
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@targetUserId", targetUserId.Trim());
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
                Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status,
                ResolvedByUserId, ResolutionNote, CreatedAtUtc, ResolvedAtUtc, Version
            ) VALUES (
                @id, @targetType, @roomId, @targetUserId, @reporterUserId, @reason, @note, @status,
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
            && (ex.Message.Contains("ListingReports.RoomId", StringComparison.OrdinalIgnoreCase)
                || ex.Message.Contains("ListingReports.TargetUserId", StringComparison.OrdinalIgnoreCase)))
        {
            // BR-RPT-02: partial unique indexes catch concurrent duplicate Open reports for both Listing and User targets.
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
        ReportTargetType? targetType,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ValidateOptionalFilters(status, targetType);

        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await ReadQueueTotalCountAsync(lease, status, targetType, ct).ConfigureAwait(false);
        var items = await ReadQueuePageAsync(lease, status, targetType, effectivePageSize, offset, ct).ConfigureAwait(false);

        return new PagedReportRows(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<PagedMyReportRows> ListByReporterAsync(
        string reporterUserId,
        ReportStatus? status,
        ReportTargetType? targetType,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reporterUserId);
        ValidateOptionalFilters(status, targetType);

        var normalizedReporterId = reporterUserId.Trim();
        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await ReadMyReportsTotalCountAsync(
            lease, normalizedReporterId, status, targetType, ct).ConfigureAwait(false);
        var items = await ReadMyReportsPageAsync(
            lease, normalizedReporterId, status, targetType, effectivePageSize, offset, ct).ConfigureAwait(false);

        return new PagedMyReportRows(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    public async Task<ReportQueueRow?> GetDetailRowByIdAsync(string reportId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT lr.Id,
                   lr.TargetType,
                   lr.RoomId,
                   CASE WHEN lr.TargetType = 'Listing' THEN COALESCE(r.Title, '') ELSE NULL END AS RoomTitle,
                   r.Status AS RoomStatus,
                   lr.TargetUserId,
                   CASE WHEN lr.TargetType = 'User' THEN COALESCE(tu.FullName, '') ELSE NULL END AS TargetUserName,
                   tu.Role AS TargetUserRole,
                   lr.ReporterUserId,
                   COALESCE(u.FullName, '') AS ReporterName,
                   lr.Reason,
                   lr.Note,
                   lr.Status,
                   ({HighPriorityExpression}) AS IsHighPriority,
                   lr.CreatedAtUtc,
                   lr.ResolvedAtUtc,
                   lr.ResolutionNote
            FROM ListingReports lr
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users tu ON tu.Id = lr.TargetUserId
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

    private static void ValidateOptionalFilters(ReportStatus? status, ReportTargetType? targetType)
    {
        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new DomainValidationException(
                $"Report status '{(int)status.Value}' is not valid.",
                "VALIDATION_FAILED");
        }

        if (targetType.HasValue && !Enum.IsDefined(targetType.Value))
        {
            throw new DomainValidationException(
                $"Report target type '{(int)targetType.Value}' is not valid.",
                "VALIDATION_FAILED");
        }
    }

    private static string BuildQueueWhereClause(
        SqliteCommand cmd,
        ReportStatus? status,
        ReportTargetType? targetType)
    {
        var conditions = new List<string>(2);
        if (status.HasValue)
        {
            conditions.Add("lr.Status = @status");
            cmd.Parameters.AddWithValue("@status", status.Value.ToString());
        }

        if (targetType.HasValue)
        {
            conditions.Add("lr.TargetType = @targetType");
            cmd.Parameters.AddWithValue("@targetType", targetType.Value.ToString());
        }

        return conditions.Count == 0
            ? string.Empty
            : "WHERE " + string.Join(" AND ", conditions);
    }

    private static string BuildMyReportsWhereClause(
        SqliteCommand cmd,
        string reporterUserId,
        ReportStatus? status,
        ReportTargetType? targetType)
    {
        // GUARDRAILS §1.5.6 / BR-RPT-07: strictly scope to authenticated reporter (anti-IDOR).
        var conditions = new List<string>(3) { "lr.ReporterUserId = @reporterUserId" };
        cmd.Parameters.AddWithValue("@reporterUserId", reporterUserId);

        if (status.HasValue)
        {
            conditions.Add("lr.Status = @status");
            cmd.Parameters.AddWithValue("@status", status.Value.ToString());
        }

        if (targetType.HasValue)
        {
            conditions.Add("lr.TargetType = @targetType");
            cmd.Parameters.AddWithValue("@targetType", targetType.Value.ToString());
        }

        return "WHERE " + string.Join(" AND ", conditions);
    }

    private static async Task<int> ReadQueueTotalCountAsync(
        SqliteConnectionLease lease,
        ReportStatus? status,
        ReportTargetType? targetType,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildQueueWhereClause(cmd, status, targetType);
        cmd.CommandText = $"SELECT COUNT(1) FROM ListingReports lr {whereClause};";

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<ReportQueueRow>> ReadQueuePageAsync(
        SqliteConnectionLease lease,
        ReportStatus? status,
        ReportTargetType? targetType,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildQueueWhereClause(cmd, status, targetType);

        // BR-RPT-05 / UC-42: Open & unfiltered queues sort High Priority first, then oldest first (FIFO);
        // resolved queues (Dismissed / ActionTaken) sort newest resolved first.
        var orderBy = status is ReportStatus.Dismissed or ReportStatus.ActionTaken
            ? "lr.ResolvedAtUtc DESC, lr.Id ASC"
            : "IsHighPriority DESC, lr.CreatedAtUtc ASC, lr.Id ASC";

        cmd.CommandText = $"""
            SELECT lr.Id,
                   lr.TargetType,
                   lr.RoomId,
                   CASE WHEN lr.TargetType = 'Listing' THEN COALESCE(r.Title, '') ELSE NULL END AS RoomTitle,
                   r.Status AS RoomStatus,
                   lr.TargetUserId,
                   CASE WHEN lr.TargetType = 'User' THEN COALESCE(tu.FullName, '') ELSE NULL END AS TargetUserName,
                   tu.Role AS TargetUserRole,
                   lr.ReporterUserId,
                   COALESCE(u.FullName, '') AS ReporterName,
                   lr.Reason,
                   lr.Note,
                   lr.Status,
                   ({HighPriorityExpression}) AS IsHighPriority,
                   lr.CreatedAtUtc,
                   lr.ResolvedAtUtc,
                   lr.ResolutionNote
            FROM ListingReports lr
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users tu ON tu.Id = lr.TargetUserId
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

    private static async Task<int> ReadMyReportsTotalCountAsync(
        SqliteConnectionLease lease,
        string reporterUserId,
        ReportStatus? status,
        ReportTargetType? targetType,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildMyReportsWhereClause(cmd, reporterUserId, status, targetType);
        cmd.CommandText = $"SELECT COUNT(1) FROM ListingReports lr {whereClause};";

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<MyReportRow>> ReadMyReportsPageAsync(
        SqliteConnectionLease lease,
        string reporterUserId,
        ReportStatus? status,
        ReportTargetType? targetType,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildMyReportsWhereClause(cmd, reporterUserId, status, targetType);

        // BR-RPT-07 / US18 AC3: newest submitted reports first.
        cmd.CommandText = $"""
            SELECT lr.Id,
                   lr.TargetType,
                   CASE WHEN lr.TargetType = 'Listing' THEN lr.RoomId ELSE lr.TargetUserId END AS TargetId,
                   CASE WHEN lr.TargetType = 'Listing' THEN COALESCE(r.Title, '') ELSE COALESCE(tu.FullName, '') END AS TargetSummary,
                   lr.Reason,
                   lr.Note,
                   lr.Status,
                   lr.CreatedAtUtc,
                   lr.ResolvedAtUtc,
                   CASE WHEN lr.Status = 'Open' THEN NULL ELSE lr.ResolutionNote END AS ResolutionNote
            FROM ListingReports lr
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users tu ON tu.Id = lr.TargetUserId
            {whereClause}
            ORDER BY lr.CreatedAtUtc DESC, lr.Id DESC
            LIMIT @pageSize OFFSET @offset;
            """;
        cmd.Parameters.AddWithValue("@pageSize", pageSize);
        cmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<MyReportRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(MapMyReportRow(reader));
        }

        return items;
    }

    private static void BindParameters(SqliteCommand cmd, ListingReport report)
    {
        cmd.Parameters.AddWithValue("@id", report.Id);
        cmd.Parameters.AddWithValue("@targetType", report.TargetType.ToString());
        cmd.Parameters.AddWithValue("@roomId", (object?)report.RoomId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@targetUserId", (object?)report.TargetUserId ?? DBNull.Value);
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
            targetType: Enum.Parse<ReportTargetType>(reader.GetString(1), ignoreCase: false),
            roomId: reader.IsDBNull(2) ? null : reader.GetString(2),
            targetUserId: reader.IsDBNull(3) ? null : reader.GetString(3),
            reporterUserId: reader.GetString(4),
            reason: Enum.Parse<ReportReason>(reader.GetString(5), ignoreCase: false),
            note: reader.IsDBNull(6) ? null : reader.GetString(6),
            status: Enum.Parse<ReportStatus>(reader.GetString(7), ignoreCase: false),
            resolvedByUserId: reader.IsDBNull(8) ? null : reader.GetString(8),
            resolutionNote: reader.IsDBNull(9) ? null : reader.GetString(9),
            createdAtUtc: ParseUtc(reader.GetString(10)),
            resolvedAtUtc: reader.IsDBNull(11) ? null : ParseUtc(reader.GetString(11)),
            version: reader.GetInt32(12));

    private static ReportQueueRow MapQueueRow(SqliteDataReader reader)
    {
        ListingStatus? roomStatus = null;
        if (!reader.IsDBNull(4)
            && Enum.TryParse<ListingStatus>(reader.GetString(4), ignoreCase: false, out var parsedRoomStatus)
            && Enum.IsDefined(parsedRoomStatus))
        {
            roomStatus = parsedRoomStatus;
        }

        UserRole? targetUserRole = null;
        if (!reader.IsDBNull(7)
            && Enum.TryParse<UserRole>(reader.GetString(7), ignoreCase: false, out var parsedUserRole)
            && Enum.IsDefined(parsedUserRole))
        {
            targetUserRole = parsedUserRole;
        }

        return new ReportQueueRow(
            Id: reader.GetString(0),
            TargetType: Enum.Parse<ReportTargetType>(reader.GetString(1), ignoreCase: false),
            RoomId: reader.IsDBNull(2) ? null : reader.GetString(2),
            RoomTitle: reader.IsDBNull(3) ? null : reader.GetString(3),
            RoomStatus: roomStatus,
            TargetUserId: reader.IsDBNull(5) ? null : reader.GetString(5),
            TargetUserName: reader.IsDBNull(6) ? null : reader.GetString(6),
            TargetUserRole: targetUserRole,
            ReporterId: reader.GetString(8),
            ReporterName: reader.GetString(9),
            Reason: Enum.Parse<ReportReason>(reader.GetString(10), ignoreCase: false),
            Note: reader.IsDBNull(11) ? null : reader.GetString(11),
            Status: Enum.Parse<ReportStatus>(reader.GetString(12), ignoreCase: false),
            IsHighPriority: reader.GetInt64(13) != 0,
            CreatedAtUtc: ParseUtc(reader.GetString(14)),
            ResolvedAtUtc: reader.IsDBNull(15) ? null : ParseUtc(reader.GetString(15)),
            ResolutionNote: reader.IsDBNull(16) ? null : reader.GetString(16));
    }

    private static MyReportRow MapMyReportRow(SqliteDataReader reader) =>
        new(
            Id: reader.GetString(0),
            TargetType: Enum.Parse<ReportTargetType>(reader.GetString(1), ignoreCase: false),
            TargetId: reader.GetString(2),
            TargetSummary: reader.GetString(3),
            Reason: Enum.Parse<ReportReason>(reader.GetString(4), ignoreCase: false),
            Note: reader.IsDBNull(5) ? null : reader.GetString(5),
            Status: Enum.Parse<ReportStatus>(reader.GetString(6), ignoreCase: false),
            CreatedAtUtc: ParseUtc(reader.GetString(7)),
            ResolvedAtUtc: reader.IsDBNull(8) ? null : ParseUtc(reader.GetString(8)),
            ResolutionNote: reader.IsDBNull(9) ? null : reader.GetString(9));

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
