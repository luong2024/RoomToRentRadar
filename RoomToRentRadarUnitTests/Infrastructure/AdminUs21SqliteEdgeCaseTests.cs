using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Audit;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class AdminUs21SqliteEdgeCaseTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);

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

    [Test]
    public async Task DashboardQuery_LowRatedBoundaryAndStatuses_FlagsOnlyAvailableStrictlyBelowTwoPointFive()
    {
        using var db = new InMemorySqliteTestDatabase();
        using var lease = db.OpenConnection();
        var conn = lease.Connection;

        AdminUs21SqliteSeedHelper.SeedUser(conn, "stu-1", "stu1@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null, FixedNow);
        AdminUs21SqliteSeedHelper.SeedUser(conn, "stu-2", "stu2@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null, FixedNow);
        AdminUs21SqliteSeedHelper.SeedUser(conn, "stu-3", "stu3@ictu.edu.vn", "Student", isVerified: true, landlordStatus: null, FixedNow);
        AdminUs21SqliteSeedHelper.SeedUser(conn, "ll-1", "ll1@ictu.edu.vn", "Landlord", isVerified: true, landlordStatus: "Approved", FixedNow);
        AdminUs21SqliteSeedHelper.SeedUser(conn, "ll-2", "ll2@ictu.edu.vn", "Landlord", isVerified: false, landlordStatus: "Rejected", FixedNow);

        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-exact-25", "ll-1", "Available", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-below-25", "ll-1", "Available", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-no-review", "ll-1", "Available", FixedNow);

        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-rented", "ll-1", "Rented", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-unpub", "ll-1", "Unpublished", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-pending", "ll-1", "PendingReview", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-rejected", "ll-1", "Rejected", FixedNow);
        AdminUs21SqliteSeedHelper.SeedRoom(conn, "room-suspended", "ll-1", "Suspended", FixedNow);

        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-1", "room-exact-25", "stu-1", 2, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-2", "room-exact-25", "stu-2", 3, FixedNow);

        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-3", "room-below-25", "stu-1", 1, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-4", "room-below-25", "stu-2", 2, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-5", "room-below-25", "stu-3", 4, FixedNow);

        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-6", "room-rented", "stu-1", 1, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-7", "room-unpub", "stu-1", 1, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-8", "room-pending", "stu-1", 1, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-9", "room-rejected", "stu-1", 1, FixedNow);
        AdminUs21SqliteSeedHelper.SeedReview(conn, "r-10", "room-suspended", "stu-1", 1, FixedNow);

        AdminUs21SqliteSeedHelper.SeedReport(conn, "rpt-1", "Listing", "room-below-25", null, "stu-1", "Open", FixedNow);
        AdminUs21SqliteSeedHelper.SeedReport(conn, "rpt-2", "User", null, "ll-1", "stu-2", "Open", FixedNow);
        AdminUs21SqliteSeedHelper.SeedReport(conn, "rpt-3", "Listing", "room-exact-25", null, "stu-1", "ActionTaken", FixedNow);
        AdminUs21SqliteSeedHelper.SeedReport(conn, "rpt-4", "User", null, "ll-2", "stu-3", "Dismissed", FixedNow);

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
}
