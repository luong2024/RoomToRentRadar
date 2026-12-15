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
                   ResolvedByUserId, EnforcementAction, ResolutionNote, ConversationId,
                   CreatedAtUtc, ResolvedAtUtc, Version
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
                ResolvedByUserId, EnforcementAction, ResolutionNote, ConversationId,
                CreatedAtUtc, ResolvedAtUtc, Version
            ) VALUES (
                @id, @targetType, @roomId, @targetUserId, @reporterUserId, @reason, @note, @status,
                @resolvedByUserId, @enforcementAction, @resolutionNote, @conversationId,
                @createdAtUtc, @resolvedAtUtc, @version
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
                EnforcementAction = @enforcementAction,
                ResolutionNote = @resolutionNote,
                ResolvedAtUtc = @resolvedAtUtc,
                Version = @nextVersion
            WHERE Id = @id AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", report.Id);
        cmd.Parameters.AddWithValue("@status", report.Status.ToString());
        cmd.Parameters.AddWithValue("@resolvedByUserId", (object?)report.ResolvedByUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@enforcementAction", report.EnforcementAction.HasValue ? report.EnforcementAction.Value.ToString() : DBNull.Value);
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
        ReportReason? reason,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ValidateOptionalFilters(status, targetType, reason);

        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        var totalCount = await ReadQueueTotalCountAsync(lease, status, targetType, reason, ct).ConfigureAwait(false);
        var items = await ReadQueuePageAsync(lease, status, targetType, reason, effectivePageSize, offset, ct).ConfigureAwait(false);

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
        ValidateOptionalFilters(status, targetType, reason: null);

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
                   lr.ResolutionNote,
                   lr.EnforcementAction,
                   lr.ConversationId,
                   lr.Version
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

    public async Task<ReportDetailRow?> GetFullDetailByIdAsync(
        string reportId,
        int maxChatMessages = 10,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportId);
        if (maxChatMessages < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxChatMessages), maxChatMessages, "Max chat messages must be at least 1.");
        }

        var normalizedId = reportId.Trim();
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT lr.Id,
                   lr.TargetType,
                   lr.Reason,
                   lr.Note,
                   lr.Status,
                   ({HighPriorityExpression}) AS IsHighPriority,
                   lr.ResolvedByUserId,
                   res.FullName AS ResolvedByUserName,
                   lr.EnforcementAction,
                   lr.ResolutionNote,
                   lr.ConversationId,
                   lr.CreatedAtUtc,
                   lr.ResolvedAtUtc,
                   lr.Version,
                   lr.ReporterUserId,
                   COALESCE(rep.FullName, '') AS ReporterFullName,
                   COALESCE(rep.Email, '') AS ReporterEmail,
                   COALESCE(rep.Role, 'Student') AS ReporterRole,
                   lr.RoomId,
                   r.Title AS RoomTitle,
                   r.Status AS RoomStatus,
                   r.MonthlyRentVnd,
                   r.AddressLine,
                   r.Ward,
                   r.District,
                   (SELECT p.ThumbPath
                    FROM RoomPhotos p
                    WHERE p.RoomId = r.Id
                    ORDER BY CASE WHEN p.Kind = 'Standard' THEN 0 ELSE 1 END, p.SortOrder ASC, p.Id ASC
                    LIMIT 1) AS CoverThumbPath,
                   r.LandlordId,
                   ll.FullName AS LandlordName,
                   ll.Email AS LandlordEmail,
                   ll.PhoneNumber AS LandlordPhoneNumber,
                   ll.IsVerified AS LandlordIsVerified,
                   ll.IsLockedByAdmin AS LandlordIsLockedByAdmin,
                   ll.LockoutEndUtc AS LandlordLockoutEndUtc,
                   lr.TargetUserId,
                   tu.FullName AS TargetUserFullName,
                   tu.Email AS TargetUserEmail,
                   tu.PhoneNumber AS TargetUserPhoneNumber,
                   tu.Role AS TargetUserRole,
                   tu.IsVerified AS TargetUserIsVerified,
                   tu.IsLockedByAdmin AS TargetUserIsLockedByAdmin,
                   tu.LockoutEndUtc AS TargetUserLockoutEndUtc,
                   tu.AdminLockReason AS TargetUserAdminLockReason,
                   tu.CreatedAtUtc AS TargetUserCreatedAtUtc
            FROM ListingReports lr
            LEFT JOIN Users rep ON rep.Id = lr.ReporterUserId
            LEFT JOIN Users res ON res.Id = lr.ResolvedByUserId
            LEFT JOIN Rooms r ON r.Id = lr.RoomId
            LEFT JOIN Users ll ON ll.Id = r.LandlordId
            LEFT JOIN Users tu ON tu.Id = lr.TargetUserId
            WHERE lr.Id = @id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", normalizedId);

        string id;
        ReportTargetType targetType;
        ReportReason reason;
        string? note;
        ReportStatus status;
        bool isHighPriority;
        string? resolvedByUserId;
        string? resolvedByUserName;
        ReportEnforcementAction? enforcementAction;
        string? resolutionNote;
        string? conversationId;
        DateTime createdAtUtc;
        DateTime? resolvedAtUtc;
        int version;
        ReportReporterRow reporter;
        ReportListingContextRow? listing = null;
        ReportUserContextRow? targetUser = null;
        string? roomId;
        string? subjectUserId;

        await using (var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            id = reader.GetString(0);
            targetType = Enum.Parse<ReportTargetType>(reader.GetString(1), ignoreCase: false);
            reason = Enum.Parse<ReportReason>(reader.GetString(2), ignoreCase: false);
            note = reader.IsDBNull(3) ? null : reader.GetString(3);
            status = Enum.Parse<ReportStatus>(reader.GetString(4), ignoreCase: false);
            isHighPriority = reader.GetInt64(5) != 0;
            resolvedByUserId = reader.IsDBNull(6) ? null : reader.GetString(6);
            resolvedByUserName = reader.IsDBNull(7) ? null : reader.GetString(7);
            enforcementAction = ParseOptionalEnforcementAction(reader, 8);
            resolutionNote = reader.IsDBNull(9) ? null : reader.GetString(9);
            conversationId = reader.IsDBNull(10) ? null : reader.GetString(10);
            createdAtUtc = ParseUtc(reader.GetString(11));
            resolvedAtUtc = reader.IsDBNull(12) ? null : ParseUtc(reader.GetString(12));
            version = reader.GetInt32(13);

            reporter = new ReportReporterRow(
                Id: reader.GetString(14),
                FullName: reader.GetString(15),
                Email: reader.GetString(16),
                Role: ParseUserRoleOrDefault(reader.GetString(17)));

            roomId = reader.IsDBNull(18) ? null : reader.GetString(18);
            var targetUserId = reader.IsDBNull(33) ? null : reader.GetString(33);

            if (targetType == ReportTargetType.Listing && roomId is not null && !reader.IsDBNull(19))
            {
                var landlordId = reader.IsDBNull(26) ? string.Empty : reader.GetString(26);
                listing = new ReportListingContextRow(
                    RoomId: roomId,
                    Title: reader.GetString(19),
                    Status: Enum.Parse<ListingStatus>(reader.GetString(20), ignoreCase: false),
                    MonthlyRentVnd: reader.GetInt64(21),
                    AddressDisplay: BuildAddressDisplay(
                        reader.IsDBNull(22) ? null : reader.GetString(22),
                        reader.IsDBNull(23) ? null : reader.GetString(23),
                        reader.IsDBNull(24) ? null : reader.GetString(24)),
                    CoverThumbStoragePath: reader.IsDBNull(25) ? null : reader.GetString(25),
                    LandlordId: landlordId,
                    LandlordName: reader.IsDBNull(27) ? string.Empty : reader.GetString(27),
                    LandlordEmail: reader.IsDBNull(28) ? string.Empty : reader.GetString(28),
                    LandlordPhoneNumber: reader.IsDBNull(29) ? null : reader.GetString(29),
                    LandlordIsVerified: !reader.IsDBNull(30) && reader.GetInt64(30) != 0,
                    LandlordIsLockedByAdmin: !reader.IsDBNull(31) && reader.GetInt64(31) != 0,
                    LandlordLockoutEndUtc: reader.IsDBNull(32) ? null : ParseUtc(reader.GetString(32)));
                subjectUserId = string.IsNullOrWhiteSpace(landlordId) ? null : landlordId;
            }
            else if (targetType == ReportTargetType.User && targetUserId is not null && !reader.IsDBNull(34))
            {
                targetUser = new ReportUserContextRow(
                    UserId: targetUserId,
                    FullName: reader.GetString(34),
                    Email: reader.IsDBNull(35) ? string.Empty : reader.GetString(35),
                    PhoneNumber: reader.IsDBNull(36) ? null : reader.GetString(36),
                    Role: ParseUserRoleOrDefault(reader.IsDBNull(37) ? null : reader.GetString(37)),
                    IsVerified: !reader.IsDBNull(38) && reader.GetInt64(38) != 0,
                    IsLockedByAdmin: !reader.IsDBNull(39) && reader.GetInt64(39) != 0,
                    LockoutEndUtc: reader.IsDBNull(40) ? null : ParseUtc(reader.GetString(40)),
                    AdminLockReason: reader.IsDBNull(41) ? null : reader.GetString(41),
                    CreatedAtUtc: reader.IsDBNull(42) ? createdAtUtc : ParseUtc(reader.GetString(42)));
                subjectUserId = targetUserId;
            }
            else
            {
                subjectUserId = targetUserId;
            }
        }

        var violationHistoryCount = subjectUserId is null
            ? 0
            : await ReadAccountViolationHistoryCountAsync(lease, id, subjectUserId, ct).ConfigureAwait(false);

        var openReportsCount = await ReadOpenReportsCountAsync(
            lease,
            targetType,
            targetType == ReportTargetType.Listing ? roomId : subjectUserId,
            ct).ConfigureAwait(false);

        ReportChatSnippetRow? chatSnippet = null;
        if (conversationId is not null)
        {
            chatSnippet = await ReadChatSnippetAsync(lease, conversationId, createdAtUtc, maxChatMessages, ct)
                .ConfigureAwait(false);
        }

        return new ReportDetailRow(
            Id: id,
            TargetType: targetType,
            Reason: reason,
            Note: note,
            Status: status,
            IsHighPriority: isHighPriority,
            ViolationHistoryCount: violationHistoryCount,
            OpenReportsCount: openReportsCount,
            Reporter: reporter,
            Listing: listing,
            TargetUser: targetUser,
            ChatSnippet: chatSnippet,
            ResolvedByUserId: resolvedByUserId,
            ResolvedByUserName: resolvedByUserName,
            EnforcementAction: enforcementAction,
            ResolutionNote: resolutionNote,
            CreatedAtUtc: createdAtUtc,
            ResolvedAtUtc: resolvedAtUtc,
            Version: version);
    }

    private static void ValidateOptionalFilters(
        ReportStatus? status,
        ReportTargetType? targetType,
        ReportReason? reason)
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

        if (reason.HasValue && !Enum.IsDefined(reason.Value))
        {
            throw new DomainValidationException(
                $"Report reason '{(int)reason.Value}' is not valid.",
                "VALIDATION_FAILED");
        }
    }

    private static string BuildQueueWhereClause(
        SqliteCommand cmd,
        ReportStatus? status,
        ReportTargetType? targetType,
        ReportReason? reason)
    {
        var conditions = new List<string>(3);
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

        if (reason.HasValue)
        {
            conditions.Add("lr.Reason = @reason");
            cmd.Parameters.AddWithValue("@reason", reason.Value.ToString());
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
        ReportReason? reason,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildQueueWhereClause(cmd, status, targetType, reason);
        cmd.CommandText = $"SELECT COUNT(1) FROM ListingReports lr {whereClause};";

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<ReportQueueRow>> ReadQueuePageAsync(
        SqliteConnectionLease lease,
        ReportStatus? status,
        ReportTargetType? targetType,
        ReportReason? reason,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildQueueWhereClause(cmd, status, targetType, reason);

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
                   lr.ResolutionNote,
                   lr.EnforcementAction,
                   lr.ConversationId,
                   lr.Version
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

    private static async Task<int> ReadAccountViolationHistoryCountAsync(
        SqliteConnectionLease lease,
        string excludedReportId,
        string subjectUserId,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(1)
            FROM ListingReports lr2
            LEFT JOIN Rooms r2 ON r2.Id = lr2.RoomId
            WHERE lr2.Status = 'ActionTaken'
              AND lr2.Id <> @reportId
              AND (
                  (lr2.TargetType = 'User' AND lr2.TargetUserId = @subjectUserId)
                  OR (lr2.TargetType = 'Listing' AND r2.LandlordId = @subjectUserId)
              );
            """;
        cmd.Parameters.AddWithValue("@reportId", excludedReportId);
        cmd.Parameters.AddWithValue("@subjectUserId", subjectUserId);

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<int> ReadOpenReportsCountAsync(
        SqliteConnectionLease lease,
        ReportTargetType targetType,
        string? targetId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(targetId))
        {
            return 0;
        }

        await using var cmd = lease.CreateCommand();
        cmd.CommandText = targetType == ReportTargetType.Listing
            ? """
              SELECT COUNT(1)
              FROM ListingReports
              WHERE TargetType = 'Listing'
                AND RoomId = @targetId
                AND Status = 'Open';
              """
            : """
              SELECT COUNT(1)
              FROM ListingReports
              WHERE TargetType = 'User'
                AND TargetUserId = @targetId
                AND Status = 'Open';
              """;
        cmd.Parameters.AddWithValue("@targetId", targetId);

        var count = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<ReportChatSnippetRow?> ReadChatSnippetAsync(
        SqliteConnectionLease lease,
        string conversationId,
        DateTime reportCreatedAtUtc,
        int maxChatMessages,
        CancellationToken ct)
    {
        string? roomId;
        string? roomTitle;

        await using (var convCmd = lease.CreateCommand())
        {
            convCmd.CommandText = """
                SELECT c.RoomId, COALESCE(r.Title, '')
                FROM Conversations c
                LEFT JOIN Rooms r ON r.Id = c.RoomId
                WHERE c.Id = @conversationId
                LIMIT 1;
                """;
            convCmd.Parameters.AddWithValue("@conversationId", conversationId);

            await using var convReader = await convCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await convReader.ReadAsync(ct).ConfigureAwait(false))
            {
                return null;
            }

            roomId = convReader.GetString(0);
            roomTitle = convReader.GetString(1);
        }

        var messages = new List<ReportChatMessageRow>();
        await using (var msgCmd = lease.CreateCommand())
        {
            msgCmd.CommandText = """
                SELECT m.Id,
                       m.SenderId,
                       COALESCE(u.FullName, '') AS SenderName,
                       COALESCE(u.Role, 'Student') AS SenderRole,
                       m.Body,
                       m.SentAtUtc
                FROM Messages m
                LEFT JOIN Users u ON u.Id = m.SenderId
                WHERE m.ConversationId = @conversationId
                  AND m.SentAtUtc <= @createdAtUtc
                ORDER BY m.SentAtUtc DESC, m.Id DESC
                LIMIT @limit;
                """;
            msgCmd.Parameters.AddWithValue("@conversationId", conversationId);
            msgCmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(reportCreatedAtUtc));
            msgCmd.Parameters.AddWithValue("@limit", maxChatMessages);

            await using var msgReader = await msgCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await msgReader.ReadAsync(ct).ConfigureAwait(false))
            {
                messages.Add(new ReportChatMessageRow(
                    Id: msgReader.GetString(0),
                    SenderId: msgReader.GetString(1),
                    SenderName: msgReader.GetString(2),
                    SenderRole: ParseUserRoleOrDefault(msgReader.GetString(3)),
                    Body: msgReader.GetString(4),
                    SentAtUtc: ParseUtc(msgReader.GetString(5))));
            }
        }

        messages.Reverse();

        return new ReportChatSnippetRow(
            ConversationId: conversationId,
            RoomId: roomId,
            RoomTitle: roomTitle,
            Messages: messages);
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
        cmd.Parameters.AddWithValue("@enforcementAction", report.EnforcementAction.HasValue ? report.EnforcementAction.Value.ToString() : DBNull.Value);
        cmd.Parameters.AddWithValue("@resolutionNote", (object?)report.ResolutionNote ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@conversationId", (object?)report.ConversationId ?? DBNull.Value);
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
            enforcementAction: ParseOptionalEnforcementAction(reader, 9),
            resolutionNote: reader.IsDBNull(10) ? null : reader.GetString(10),
            conversationId: reader.IsDBNull(11) ? null : reader.GetString(11),
            createdAtUtc: ParseUtc(reader.GetString(12)),
            resolvedAtUtc: reader.IsDBNull(13) ? null : ParseUtc(reader.GetString(13)),
            version: reader.GetInt32(14));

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
            ResolutionNote: reader.IsDBNull(16) ? null : reader.GetString(16),
            EnforcementAction: ParseOptionalEnforcementAction(reader, 17),
            ConversationId: reader.IsDBNull(18) ? null : reader.GetString(18),
            Version: reader.GetInt32(19));
    }

    private static ReportEnforcementAction? ParseOptionalEnforcementAction(SqliteDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        var raw = reader.GetString(ordinal);
        return Enum.TryParse<ReportEnforcementAction>(raw, ignoreCase: false, out var parsed)
            && Enum.IsDefined(parsed)
            ? parsed
            : null;
    }

    private static UserRole ParseUserRoleOrDefault(string? raw) =>
        !string.IsNullOrWhiteSpace(raw)
        && Enum.TryParse<UserRole>(raw, ignoreCase: false, out var parsed)
        && Enum.IsDefined(parsed)
            ? parsed
            : UserRole.Student;

    private static string BuildAddressDisplay(string? addressLine, string? ward, string? district)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(addressLine))
        {
            parts.Add(addressLine.Trim());
        }

        if (!string.IsNullOrWhiteSpace(ward))
        {
            parts.Add(ward.Trim());
        }

        if (!string.IsNullOrWhiteSpace(district))
        {
            parts.Add(district.Trim());
        }

        return string.Join(", ", parts);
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
