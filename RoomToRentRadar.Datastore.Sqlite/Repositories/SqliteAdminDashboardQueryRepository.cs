using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// Real-time SQLite KPI query adapter for the Admin Dashboard (US21 AC1, BR-ADM-05).
/// </summary>
public sealed class SqliteAdminDashboardQueryRepository : IAdminDashboardQueryRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteAdminDashboardQueryRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<AdminDashboardSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        var conn = _dbContext.CreateOpenConnection();
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    (SELECT COUNT(1) FROM Users WHERE Role = 'Student') AS TotalStudents,
                    (SELECT COUNT(1) FROM Users WHERE Role = 'Landlord') AS TotalLandlords,
                    (SELECT COUNT(1) FROM Users WHERE Role = 'Admin') AS TotalAdmins,
                    (SELECT COUNT(1) FROM Users WHERE Role = 'Landlord' AND LandlordVerificationStatus = 'Pending') AS PendingLandlordsCount,
                    (SELECT COUNT(1) FROM Rooms WHERE Status = 'Available') AS ActiveListingsCount,
                    (SELECT COUNT(1) FROM Rooms WHERE Status = 'Suspended') AS SuspendedListingsCount,
                    (SELECT COUNT(1) FROM ListingReports WHERE Status = 'Open') AS OpenReportsCount,
                    (SELECT COUNT(1)
                     FROM Rooms r
                     WHERE r.Status = 'Available'
                       AND EXISTS (
                           SELECT 1
                           FROM RoomReviews rr
                           WHERE rr.RoomId = r.Id
                           GROUP BY rr.RoomId
                           HAVING AVG(CAST(rr.Rating AS REAL)) < @lowRatingThreshold
                       )) AS LowRatedFlaggedCount;
                """;
            cmd.Parameters.AddWithValue("@lowRatingThreshold", RoomRatingSummary.LowTierUpperExclusive);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                return new AdminDashboardSummaryDto(
                    new AdminUsersByRoleCountDto(0, 0, 0, 0),
                    0,
                    new AdminListingsSummaryCountDto(0, 0, 0),
                    0,
                    DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
            }

            var totalStudents = Convert.ToInt32(reader.GetInt64(0), CultureInfo.InvariantCulture);
            var totalLandlords = Convert.ToInt32(reader.GetInt64(1), CultureInfo.InvariantCulture);
            var totalAdmins = Convert.ToInt32(reader.GetInt64(2), CultureInfo.InvariantCulture);
            var totalUsers = totalStudents + totalLandlords + totalAdmins;

            var pendingLandlordsCount = Convert.ToInt32(reader.GetInt64(3), CultureInfo.InvariantCulture);
            var activeListingsCount = Convert.ToInt32(reader.GetInt64(4), CultureInfo.InvariantCulture);
            var suspendedListingsCount = Convert.ToInt32(reader.GetInt64(5), CultureInfo.InvariantCulture);
            var openReportsCount = Convert.ToInt32(reader.GetInt64(6), CultureInfo.InvariantCulture);
            var lowRatedFlaggedCount = Convert.ToInt32(reader.GetInt64(7), CultureInfo.InvariantCulture);

            return new AdminDashboardSummaryDto(
                UsersByRole: new AdminUsersByRoleCountDto(
                    TotalStudents: totalStudents,
                    TotalLandlords: totalLandlords,
                    TotalAdmins: totalAdmins,
                    TotalUsers: totalUsers),
                PendingLandlordsCount: pendingLandlordsCount,
                Listings: new AdminListingsSummaryCountDto(
                    ActiveCount: activeListingsCount,
                    SuspendedCount: suspendedListingsCount,
                    LowRatedFlaggedCount: lowRatedFlaggedCount),
                OpenReportsCount: openReportsCount,
                GeneratedAtUtc: DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
        }
        finally
        {
            ReleaseConnection(conn);
        }
    }

    private void ReleaseConnection(SqliteConnection conn)
    {
        if (!_dbContext.OwnsSharedConnection)
        {
            conn.Dispose();
        }
    }
}
