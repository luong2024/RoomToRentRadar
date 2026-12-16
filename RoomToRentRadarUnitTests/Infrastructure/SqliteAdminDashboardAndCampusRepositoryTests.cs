using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SqliteAdminDashboardAndCampusRepositoryTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task DashboardQuery_GetSummaryAsync_CountsRolesPendingLandlordsListingsReportsAndLowRatedFlagged()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var conn = dbContext.CreateOpenConnection();

        // Seed additional users: 1 Student, 2 Landlords (1 Pending, 1 Approved), 1 Admin
        SeedUser(conn, "stu-1", "stu1@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null);
        SeedUser(conn, "ll-pending", "llp@ictu.edu.vn", "Landlord", isVerified: false, landlordStatus: "Pending");
        SeedUser(conn, "ll-approved", "lla@ictu.edu.vn", "Landlord", isVerified: true, landlordStatus: "Approved");
        SeedUser(conn, "adm-1", "adm1@ictu.edu.vn", "Admin", isVerified: true, landlordStatus: null);

        // Seed rooms:
        // - room-low: Available, avg rating = (1 + 2)/2 = 1.5 (< 2.5 => flagged)
        // - room-ok: Available, avg rating = (3 + 4)/2 = 3.5 (>= 2.5 => not flagged)
        // - room-suspended: Suspended, avg rating = 1.0 (not active => not counted in LowRatedFlaggedCount)
        SeedRoom(conn, "room-low", "ll-approved", "Available");
        SeedRoom(conn, "room-ok", "ll-approved", "Available");
        SeedRoom(conn, "room-suspended", "ll-approved", "Suspended");

        SeedReview(conn, "rev-1", "room-low", "stu-1", 1);
        SeedReview(conn, "rev-2", "room-low", "ll-pending", 2);
        SeedReview(conn, "rev-3", "room-ok", "stu-1", 3);
        SeedReview(conn, "rev-4", "room-ok", "ll-pending", 4);
        SeedReview(conn, "rev-5", "room-suspended", "stu-1", 1);

        // Seed reports: 2 Open (1 Listing, 1 User) + 1 Dismissed
        SeedReport(conn, "rpt-1", "Listing", roomId: "room-low", targetUserId: null, reporterId: "stu-1", status: "Open");
        SeedReport(conn, "rpt-2", "User", roomId: null, targetUserId: "ll-pending", reporterId: "stu-1", status: "Open");
        SeedReport(conn, "rpt-3", "Listing", roomId: "room-ok", targetUserId: null, reporterId: "stu-1", status: "Dismissed");

        var repo = new SqliteAdminDashboardQueryRepository(dbContext);
        var summary = await repo.GetSummaryAsync();

        Assert.Multiple(() =>
        {
            Assert.That(summary.UsersByRole.TotalStudents, Is.EqualTo(1));
            Assert.That(summary.UsersByRole.TotalLandlords, Is.EqualTo(2));
            Assert.That(summary.UsersByRole.TotalAdmins, Is.EqualTo(1));
            Assert.That(summary.UsersByRole.TotalUsers, Is.EqualTo(4));
            Assert.That(summary.PendingLandlordsCount, Is.EqualTo(1));
            Assert.That(summary.Listings.ActiveCount, Is.EqualTo(2));
            Assert.That(summary.Listings.SuspendedCount, Is.EqualTo(1));
            Assert.That(summary.Listings.LowRatedFlaggedCount, Is.EqualTo(1));
            Assert.That(summary.OpenReportsCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task CampusRepository_UpdateAsync_PersistsChangesAndEnforcesOptimisticConcurrency()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var repo = new SqliteCampusRepository(dbContext);

        var ictu = await repo.GetByIdAsync("ICTU");
        Assert.That(ictu, Is.Not.Null);
        Assert.That(ictu!.Version, Is.EqualTo(1));

        ictu.UpdateDetails(
            name: "ĐH CNTT & TT (Verified)",
            shortName: "ICTU",
            address: "Đường Z115, Quyết Thắng, Thái Nguyên",
            latitude: 21.5855,
            longitude: 105.8069,
            isCoordinatesVerified: true,
            updatedAtUtc: FixedNow);

        await repo.UpdateAsync(ictu, expectedVersion: 1);

        var reloaded = await repo.GetByIdAsync("ICTU");
        Assert.Multiple(() =>
        {
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Name, Is.EqualTo("ĐH CNTT & TT (Verified)"));
            Assert.That(reloaded.Address, Is.EqualTo("Đường Z115, Quyết Thắng, Thái Nguyên"));
            Assert.That(reloaded.IsCoordinatesVerified, Is.True);
            Assert.That(reloaded.Version, Is.EqualTo(2));
            Assert.That(reloaded.UpdatedAtUtc, Is.EqualTo(FixedNow));
        });

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await repo.UpdateAsync(reloaded!, expectedVersion: 1));

        var missing = new Campus("MISSING", "Missing", "MSG", 21.0, 105.0, false, 99);
        Assert.ThrowsAsync<EntityNotFoundException>(async () =>
            await repo.UpdateAsync(missing, expectedVersion: 1));
    }

    [Test]
    public async Task AuditLogRepository_QueryAsync_FiltersByActorEmailAndUserIdWithLikeEscaping()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var repo = new SqliteAuditLogRepository(dbContext);

        await repo.InsertAsync(new AuditLogEntry(
            null, "admin-01", "admin_team@ictu.edu.vn", "Admin", "CAMPUS_UPDATED", "Campus", "ICTU",
            null, null, null, 200, 12, true, null, FixedNow));
        await repo.InsertAsync(new AuditLogEntry(
            null, "student-01", "student.one@ictu.edu.vn", "Student", "USER_LOGIN", "User", "student-01",
            null, null, null, 200, 10, true, null, FixedNow.AddMinutes(1)));

        var byEmail = await repo.QueryAsync(new AuditLogQueryRequest(Actor: "admin_team"));
        var byUserId = await repo.QueryAsync(new AuditLogQueryRequest(Actor: "student-01"));

        Assert.Multiple(() =>
        {
            Assert.That(byEmail.TotalCount, Is.EqualTo(1));
            Assert.That(byEmail.Items[0].Action, Is.EqualTo("CAMPUS_UPDATED"));
            Assert.That(byUserId.TotalCount, Is.EqualTo(1));
            Assert.That(byUserId.Items[0].UserId, Is.EqualTo("student-01"));
        });
    }

    private static void SeedUser(
        SqliteConnection conn,
        string id,
        string email,
        string role,
        bool isVerified,
        string? landlordStatus)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage,
                Version, LandlordVerificationStatus, IsLockedByAdmin
            ) VALUES (
                @id, @email, @normalizedEmail, @id, NULL, @role, 'Local',
                NULL, NULL, NULL, @isVerified, 0,
                NULL, @now, @now, 'ICTU', 'en',
                1, @llStatus, 0
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@isVerified", isVerified ? 1 : 0);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@llStatus", (object?)landlordStatus ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static void SeedRoom(SqliteConnection conn, string id, string landlordId, string status)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd,
                AreaM2, AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @id, 'Desc', 'Single', 2000000, 2000000,
                20, '123 Z115', 'Quyet Thang', 'Thai Nguyen', 21.5851, 105.8066,
                @status, 0, 0, @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedReview(SqliteConnection conn, string id, string roomId, string studentId, int rating)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomReviews (Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES (@id, @roomId, @studentId, @rating, 'Test', @now, @now, 1);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@rating", rating);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void SeedReport(
        SqliteConnection conn,
        string id,
        string targetType,
        string? roomId,
        string? targetUserId,
        string reporterId,
        string status)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ListingReports (
                Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version
            ) VALUES (
                @id, @targetType, @roomId, @targetUserId, @reporterId, 'Scam', 'Note', @status, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@targetType", targetType);
        cmd.Parameters.AddWithValue("@roomId", (object?)roomId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@targetUserId", (object?)targetUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@reporterId", reporterId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@now", FixedNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
