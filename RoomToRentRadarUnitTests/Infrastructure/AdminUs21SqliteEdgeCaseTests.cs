using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US21 / T21.3 SQLite edge-case tests covering Admin Dashboard KPI boundaries (AC1, BR-ADM-05),
/// Campus multi-version concurrency lifecycle (AC2, BR-ADM-06, ADR-012), and AuditLog combined filtering,
/// LIKE escaping, and multi-page pagination (AC3, BR-ADM-07, UC-44).
/// </summary>
[TestFixture]
public class AdminUs21SqliteEdgeCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

    // BR-ADM-05: Empty database baseline returns zero across all KPI counters.
    [Test]
    public async Task DashboardQuery_EmptyDatabase_ReturnsZeroCounters()
    {
        using var db = new InMemorySqliteTestDatabase();
        var repo = new SqliteAdminDashboardQueryRepository(db.DbContext);

        var summary = await repo.GetSummaryAsync();

        Assert.Multiple(() =>
        {
            Assert.That(summary.UsersByRole.TotalUsers, Is.Zero);
            Assert.That(summary.UsersByRole.TotalStudents, Is.Zero);
            Assert.That(summary.UsersByRole.TotalLandlords, Is.Zero);
            Assert.That(summary.UsersByRole.TotalAdmins, Is.Zero);
            Assert.That(summary.PendingLandlordsCount, Is.Zero);
            Assert.That(summary.Listings.ActiveCount, Is.Zero);
            Assert.That(summary.Listings.SuspendedCount, Is.Zero);
            Assert.That(summary.Listings.LowRatedFlaggedCount, Is.Zero);
            Assert.That(summary.OpenReportsCount, Is.Zero);
        });
    }

    // BR-ADM-05: LowRatedFlaggedCount uses strict AVG(Rating) < 2.5 and only counts Available listings.
    [Test]
    public async Task DashboardQuery_LowRatedBoundaryAndStatuses_FlagsOnlyAvailableStrictlyBelowTwoPointFive()
    {
        using var db = new InMemorySqliteTestDatabase();
        using var lease = db.OpenConnection();
        var conn = lease.Connection;

        SeedUser(conn, "stu-1", "stu1@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null);
        SeedUser(conn, "stu-2", "stu2@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null);
        SeedUser(conn, "stu-3", "stu3@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null);
        SeedUser(conn, "ll-1", "ll1@ictu.edu.vn", "Landlord", isVerified: true, landlordStatus: "Approved");
        SeedUser(conn, "ll-2", "ll2@ictu.edu.vn", "Landlord", isVerified: false, landlordStatus: "Rejected");

        // Available rooms:
        // - room-exact-25: (2 + 3) / 2 = 2.5 -> NOT flagged
        // - room-below-25: (1 + 2 + 4) / 3 = 2.333... -> FLAGGED
        // - room-no-review: no reviews -> NOT flagged
        SeedRoom(conn, "room-exact-25", "ll-1", "Available");
        SeedRoom(conn, "room-below-25", "ll-1", "Available");
        SeedRoom(conn, "room-no-review", "ll-1", "Available");

        // Non-Available rooms with rating 1.0 -> NOT flagged
        SeedRoom(conn, "room-rented", "ll-1", "Rented");
        SeedRoom(conn, "room-unpub", "ll-1", "Unpublished");
        SeedRoom(conn, "room-pending", "ll-1", "PendingReview");
        SeedRoom(conn, "room-rejected", "ll-1", "Rejected");
        SeedRoom(conn, "room-suspended", "ll-1", "Suspended");

        SeedReview(conn, "r-1", "room-exact-25", "stu-1", 2);
        SeedReview(conn, "r-2", "room-exact-25", "stu-2", 3);

        SeedReview(conn, "r-3", "room-below-25", "stu-1", 1);
        SeedReview(conn, "r-4", "room-below-25", "stu-2", 2);
        SeedReview(conn, "r-5", "room-below-25", "stu-3", 4);

        SeedReview(conn, "r-6", "room-rented", "stu-1", 1);
        SeedReview(conn, "r-7", "room-unpub", "stu-1", 1);
        SeedReview(conn, "r-8", "room-pending", "stu-1", 1);
        SeedReview(conn, "r-9", "room-rejected", "stu-1", 1);
        SeedReview(conn, "r-10", "room-suspended", "stu-1", 1);

        // Reports: 2 Open (1 Listing + 1 User), 1 ActionTaken, 1 Dismissed
        SeedReport(conn, "rpt-1", "Listing", "room-below-25", null, "stu-1", "Open");
        SeedReport(conn, "rpt-2", "User", null, "ll-1", "stu-2", "Open");
        SeedReport(conn, "rpt-3", "Listing", "room-exact-25", null, "stu-1", "ActionTaken");
        SeedReport(conn, "rpt-4", "User", null, "ll-2", "stu-3", "Dismissed");

        var repo = new SqliteAdminDashboardQueryRepository(db.DbContext);
        var summary = await repo.GetSummaryAsync();

        Assert.Multiple(() =>
        {
            Assert.That(summary.UsersByRole.TotalStudents, Is.EqualTo(3));
            Assert.That(summary.UsersByRole.TotalLandlords, Is.EqualTo(2));
            Assert.That(summary.UsersByRole.TotalAdmins, Is.Zero);
            Assert.That(summary.UsersByRole.TotalUsers, Is.EqualTo(5));
            Assert.That(summary.PendingLandlordsCount, Is.Zero);
            Assert.That(summary.Listings.ActiveCount, Is.EqualTo(3));
            Assert.That(summary.Listings.SuspendedCount, Is.EqualTo(1));
            Assert.That(summary.Listings.LowRatedFlaggedCount, Is.EqualTo(1));
            Assert.That(summary.OpenReportsCount, Is.EqualTo(2));
        });
    }

    // BR-ADM-06, ADR-012: Sequential campus updates advance Version v1 -> v2 -> v3 and clear/toggle fields.
    [Test]
    public async Task CampusRepository_SequentialUpdates_AdvancesVersionTogglesVerificationAndClearsAddress()
    {
        using var db = new InMemorySqliteTestDatabase();
        var repo = new SqliteCampusRepository(db.DbContext);

        var v1 = await repo.GetByIdAsync("ICTU");
        Assert.That(v1, Is.Not.Null);
        Assert.That(v1!.Version, Is.EqualTo(1));

        v1.UpdateDetails("ICTU v2", "ICTU", "Z115 Street", 21.5852, 105.8067, isCoordinatesVerified: true, FixedNow);
        await repo.UpdateAsync(v1, expectedVersion: 1);

        var v2 = await repo.GetByIdAsync("ICTU");
        Assert.Multiple(() =>
        {
            Assert.That(v2!.Version, Is.EqualTo(2));
            Assert.That(v2.Address, Is.EqualTo("Z115 Street"));
            Assert.That(v2.IsCoordinatesVerified, Is.True);
        });

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await repo.UpdateAsync(v2!, expectedVersion: 1));

        v2!.UpdateDetails("ICTU v3", "ICTU", "   ", 21.5853, 105.8068, isCoordinatesVerified: false, FixedNow.AddMinutes(5));
        await repo.UpdateAsync(v2, expectedVersion: 2);

        var v3 = await repo.GetByIdAsync("ICTU");
        Assert.Multiple(() =>
        {
            Assert.That(v3!.Version, Is.EqualTo(3));
            Assert.That(v3.Name, Is.EqualTo("ICTU v3"));
            Assert.That(v3.Address, Is.Null);
            Assert.That(v3.IsCoordinatesVerified, Is.False);
            Assert.That(v3.UpdatedAtUtc, Is.EqualTo(FixedNow.AddMinutes(5)));
        });
    }

    // BR-ADM-07, UC-44: Combined filter criteria match case-insensitive Action, EntityType, Actor, and UTC window.
    [Test]
    public async Task AuditLogRepository_CombinedFilterCriteria_MatchesExpectedSubset()
    {
        using var db = new InMemorySqliteTestDatabase();
        var repo = new SqliteAuditLogRepository(db.DbContext);

        await repo.InsertAsync(new AuditLogEntry(
            "log-match", "admin-1", "Admin.Lead@ictu.edu.vn", "Admin", "CAMPUS_UPDATED", "Campus", "ICTU",
            "{\"version\":2}", null, null, 200, 10, true, null, FixedNow));
        await repo.InsertAsync(new AuditLogEntry(
            "log-wrong-action", "admin-1", "Admin.Lead@ictu.edu.vn", "Admin", "USER_LOCKED", "User", "u-1",
            null, null, null, 200, 10, true, null, FixedNow));
        await repo.InsertAsync(new AuditLogEntry(
            "log-wrong-entity", "admin-1", "Admin.Lead@ictu.edu.vn", "Admin", "CAMPUS_UPDATED", "Room", "r-1",
            null, null, null, 200, 10, true, null, FixedNow));
        await repo.InsertAsync(new AuditLogEntry(
            "log-out-of-range", "admin-1", "Admin.Lead@ictu.edu.vn", "Admin", "CAMPUS_UPDATED", "Campus", "ICTU",
            null, null, null, 200, 10, true, null, FixedNow.AddHours(-2)));

        var result = await repo.QueryAsync(new AuditLogQueryRequest(
            Actor: "admin.lead",
            Action: "campus_updated",
            EntityType: "Campus",
            FromUtc: FixedNow.AddMinutes(-5),
            ToUtc: FixedNow.AddMinutes(5)));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items.Single().Id, Is.EqualTo("log-match"));
        });
    }

    // BR-ADM-07: Actor LIKE query escapes %, _, and \ literally instead of treating them as wildcards.
    [TestCase("%")]
    [TestCase("_")]
    [TestCase(@"\")]
    public async Task AuditLogRepository_ActorWithLikeWildcards_EscapesCharactersLiterally(string wildcard)
    {
        using var db = new InMemorySqliteTestDatabase();
        var repo = new SqliteAuditLogRepository(db.DbContext);

        await repo.InsertAsync(new AuditLogEntry(
            "log-plain", "user-1", "normal.user@ictu.edu.vn", "Student", "USER_LOGIN", "User", "user-1",
            null, null, null, 200, 5, true, null, FixedNow));

        var result = await repo.QueryAsync(new AuditLogQueryRequest(Actor: wildcard));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.Zero);
            Assert.That(result.Items, Is.Empty);
        });
    }

    // BR-ADM-07, UC-44: Multi-page traversal returns all records once with zero duplicates or gaps.
    [Test]
    public async Task AuditLogRepository_MultiPagePagination_TraversesAllItemsWithoutDuplicatesOrGaps()
    {
        using var db = new InMemorySqliteTestDatabase();
        var repo = new SqliteAuditLogRepository(db.DbContext);

        for (var i = 1; i <= 5; i++)
        {
            await repo.InsertAsync(new AuditLogEntry(
                $"log-{i}", "admin-1", "admin@ictu.edu.vn", "Admin", "CAMPUS_UPDATED", "Campus", "ICTU",
                null, null, null, 200, 8, true, null, FixedNow.AddSeconds(i)));
        }

        var p1 = await repo.QueryAsync(new AuditLogQueryRequest(PageNumber: 1, PageSize: 2));
        var p2 = await repo.QueryAsync(new AuditLogQueryRequest(PageNumber: 2, PageSize: 2));
        var p3 = await repo.QueryAsync(new AuditLogQueryRequest(PageNumber: 3, PageSize: 2));

        var allIds = p1.Items.Concat(p2.Items).Concat(p3.Items).Select(x => x.Id).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(p1.TotalCount, Is.EqualTo(5));
            Assert.That(p1.Items, Has.Count.EqualTo(2));
            Assert.That(p2.Items, Has.Count.EqualTo(2));
            Assert.That(p3.Items, Has.Count.EqualTo(1));
            Assert.That(allIds, Is.EqualTo(new[] { "log-5", "log-4", "log-3", "log-2", "log-1" }));
            Assert.That(allIds.Distinct().Count(), Is.EqualTo(5));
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
