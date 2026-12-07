using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// CQRS read model for the Admin moderation queues (UC-41, BR-LST-04..05). One parameterised SELECT
/// pushes the queue filter, ordering, cover thumbnail and open-report count down to SQL.
/// </summary>
public sealed class SqliteModerationRoomReadRepository : IModerationRoomReadRepository
{
    private const string OpenReportsTable = "ListingReports";
    private const string OpenReportStatus = "Open";

    private readonly SqliteDbContext _dbContext;

    public SqliteModerationRoomReadRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<PagedModerationRoomRows> ListQueueAsync(
        ModerationQueue queue,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        // GUARDRAILS 1.5.1 whitelist: a casted number must never reach a query.
        if (!Enum.IsDefined(queue))
        {
            throw new DomainValidationException(
                $"Moderation queue '{(int)queue}' is not a recognized queue.",
                "INVALID_MODERATION_QUEUE");
        }

        var effectivePageNumber = Math.Max(pageNumber, 1);
        var effectivePageSize = Math.Max(pageSize, 0);
        var offset = ((long)effectivePageNumber - 1) * effectivePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        // Known limitation (D3): T12.1 has not migrated ListingReports yet, so the count degrades to 0
        // until that table exists. No SqliteException is caught here: real DB failures must surface.
        var hasListingReports = await ListingReportsTableExistsAsync(lease, ct);
        var openReportExpression = hasListingReports
            ? $"(SELECT COUNT(1) FROM {OpenReportsTable} lr WHERE lr.RoomId = r.Id AND lr.Status = @openReportStatus)"
            : "0";

        var totalCount = await ReadTotalCountAsync(lease, queue, ct);
        var items = await ReadPageAsync(
            lease,
            queue,
            openReportExpression,
            hasListingReports,
            effectivePageSize,
            offset,
            ct);

        return new PagedModerationRoomRows(items, totalCount, effectivePageNumber, effectivePageSize);
    }

    private static async Task<bool> ListingReportsTableExistsAsync(SqliteConnectionLease lease, CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = '{OpenReportsTable}' LIMIT 1;";
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }

    private static async Task<int> ReadTotalCountAsync(
        SqliteConnectionLease lease,
        ModerationQueue queue,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildWhereClause(queue, cmd);
        cmd.CommandText = $"SELECT COUNT(1) FROM Rooms r WHERE {whereClause};";

        var count = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(count, CultureInfo.InvariantCulture);
    }

    private static async Task<IReadOnlyList<ModerationRoomRow>> ReadPageAsync(
        SqliteConnectionLease lease,
        ModerationQueue queue,
        string openReportExpression,
        bool hasListingReports,
        int pageSize,
        long offset,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        var whereClause = BuildWhereClause(queue, cmd);
        if (hasListingReports)
        {
            cmd.Parameters.AddWithValue("@openReportStatus", OpenReportStatus);
        }

        var orderClause = queue == ModerationQueue.Pending
            ? "r.CreatedAtUtc ASC, r.Id ASC"
            : "r.LastUpdatedAtUtc ASC, r.Id ASC";

        cmd.CommandText = $"""
            SELECT r.Id, r.Title, r.Status, r.NeedsReReview,
                   (SELECT p.ThumbPath FROM RoomPhotos p
                    WHERE p.RoomId = r.Id
                    ORDER BY p.SortOrder ASC, p.Id ASC LIMIT 1) AS CoverThumbPath,
                   r.LandlordId, COALESCE(u.FullName, '') AS LandlordName,
                   {openReportExpression} AS OpenReportCount,
                   r.CreatedAtUtc, r.LastUpdatedAtUtc
            FROM Rooms r
            LEFT JOIN Users u ON u.Id = r.LandlordId
            WHERE {whereClause}
            ORDER BY {orderClause}
            LIMIT @pageSize OFFSET @offset;
            """;
        cmd.Parameters.AddWithValue("@pageSize", pageSize);
        cmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<ModerationRoomRow>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(new ModerationRoomRow(
                Id: reader.GetString(0),
                Title: reader.GetString(1),
                Status: Enum.Parse<ListingStatus>(reader.GetString(2), ignoreCase: false),
                NeedsReReview: reader.GetInt64(3) != 0,
                CoverThumbPath: reader.IsDBNull(4) ? null : reader.GetString(4),
                LandlordId: reader.GetString(5),
                LandlordName: reader.GetString(6),
                OpenReportCount: (int)reader.GetInt64(7),
                CreatedAtUtc: ParseUtc(reader.GetString(8)),
                LastUpdatedAtUtc: ParseUtc(reader.GetString(9))));
        }

        return items;
    }

    private static string BuildWhereClause(ModerationQueue queue, SqliteCommand cmd)
    {
        if (queue == ModerationQueue.Pending)
        {
            cmd.Parameters.AddWithValue("@pendingStatus", ListingStatus.PendingReview.ToString());
            return "r.Status = @pendingStatus";
        }

        cmd.Parameters.AddWithValue("@availableStatus", ListingStatus.Available.ToString());
        cmd.Parameters.AddWithValue("@rentedStatus", ListingStatus.Rented.ToString());
        return "r.NeedsReReview = 1 AND r.Status IN (@availableStatus, @rentedStatus)";
    }

    private static DateTime ParseUtc(string iso8601) =>
        DateTime.Parse(iso8601, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
