using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T19.1: SQLite persistence & query tests for <see cref="SqliteUserRepository"/> as <c>IAdminUserQueryRepository</c>.
/// </summary>
[TestFixture]
public class SqliteAdminUserQueryRepositoryTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private SqliteUserRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        SQLitePCL.Batteries_V2.Init();
        _dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        _repository = new SqliteUserRepository(_dbContext);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task ListPendingLandlordsAsync_ReturnsOnlyPendingLandlordsOldestFirst()
    {
        var olderPending = User.RegisterLocal("old@ll.vn", "h", "Older Landlord", UserRole.Landlord, "0911111111", null, FixedNow.AddDays(-3));
        var newerPending = User.RegisterLocal("new@ll.vn", "h", "Newer Landlord", UserRole.Landlord, "0922222222", null, FixedNow.AddDays(-1));
        var approved = User.RegisterLocal("ok@ll.vn", "h", "Approved Landlord", UserRole.Landlord, "0933333333", null, FixedNow.AddDays(-4));
        approved.ApproveLandlord(FixedNow);
        var rejected = User.RegisterLocal("rej@ll.vn", "h", "Rejected Landlord", UserRole.Landlord, "0944444444", null, FixedNow.AddDays(-2));
        rejected.RejectLandlord("Invalid phone", FixedNow);
        var student = User.RegisterLocal("st@ictu.edu.vn", "h", "Student", UserRole.Student, null, "DTC1", FixedNow.AddDays(-5));

        foreach (var u in new[] { newerPending, olderPending, approved, rejected, student })
        {
            await _repository.AddAsync(u);
        }

        var page = await _repository.ListPendingLandlordsAsync(pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.Items.Select(u => u.Id).ToArray(), Is.EqualTo(new[] { olderPending.Id, newerPending.Id }));
        });
    }

    [Test]
    public async Task ListUsersAsync_FiltersBySearchEscapingWildcardsRoleAndStatus()
    {
        var pending = User.RegisterLocal("pending_100%@ll.vn", "h", "Landlord 100%", UserRole.Landlord, "0912345678", null, FixedNow.AddDays(-2));
        var rejected = User.RegisterLocal("rej@ll.vn", "h", "Rejected Landlord", UserRole.Landlord, "0987654321", null, FixedNow.AddDays(-1));
        rejected.RejectLandlord("Bad info", FixedNow);
        var lockedStudent = User.RegisterLocal("locked@ictu.edu.vn", "h", "Locked Student", UserRole.Student, null, "DTC2", FixedNow);
        lockedStudent.LockByAdmin("admin-1", "Abuse", FixedNow);
        var activeStudent = User.RegisterLocal("active@ictu.edu.vn", "h", "Active Student", UserRole.Student, null, "DTC3", FixedNow.AddMinutes(1));

        foreach (var u in new[] { pending, rejected, lockedStudent, activeStudent })
        {
            await _repository.AddAsync(u);
        }

        var byPercent = await _repository.ListUsersAsync("100%", null, null, FixedNow, 1, 20);
        var locked = await _repository.ListUsersAsync(null, null, "Locked", FixedNow, 1, 20);
        var rejectedLandlords = await _repository.ListUsersAsync(null, UserRole.Landlord, "RejectedLandlord", FixedNow, 1, 20);
        var activeStudents = await _repository.ListUsersAsync(null, UserRole.Student, "Active", FixedNow, 1, 20);

        Assert.Multiple(() =>
        {
            Assert.That(byPercent.Items.Select(u => u.Id), Is.EquivalentTo(new[] { pending.Id }));
            Assert.That(locked.Items.Select(u => u.Id), Is.EquivalentTo(new[] { lockedStudent.Id }));
            Assert.That(rejectedLandlords.Items.Select(u => u.Id), Is.EquivalentTo(new[] { rejected.Id }));
            Assert.That(activeStudents.Items.Select(u => u.Id), Is.EquivalentTo(new[] { activeStudent.Id }));
        });
    }

    [Test]
    public async Task UpdateAsync_RoundTripsAdminFieldsAndEnforcesOptimisticConcurrency()
    {
        var landlord = User.RegisterLocal("race@ll.vn", "h", "Race Landlord", UserRole.Landlord, "0912345678", null, FixedNow);
        await _repository.AddAsync(landlord);

        var copy1 = (await _repository.GetByIdAsync(landlord.Id))!;
        var copy2 = (await _repository.GetByIdAsync(landlord.Id))!;

        copy1.RejectLandlord("Missing docs", FixedNow.AddMinutes(1));
        copy1.LockByAdmin("admin-1", "Fraudulent registration", FixedNow.AddMinutes(2));
        await _repository.UpdateAsync(copy1);

        copy2.ApproveLandlord(FixedNow.AddMinutes(3));
        await Assert.ThatAsync(() => _repository.UpdateAsync(copy2), Throws.TypeOf<ConcurrencyConflictException>());

        var reloaded = (await _repository.GetByIdAsync(landlord.Id))!;
        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Version, Is.EqualTo(2));
            Assert.That(reloaded.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Rejected));
            Assert.That(reloaded.LandlordRejectionReason, Is.EqualTo("Missing docs"));
            Assert.That(reloaded.IsLockedByAdmin, Is.True);
            Assert.That(reloaded.AdminLockReason, Is.EqualTo("Fraudulent registration"));
            Assert.That(reloaded.AdminLockedAtUtc, Is.EqualTo(FixedNow.AddMinutes(2)));
        });
    }

    [Test]
    public async Task ListPendingLandlordsAndUsersAsync_LegacyNullStatusUnverifiedLandlord_ReturnsOnlyLegacyPendingLandlord()
    {
        // BR-ADM-01 / UC-40: legacy Landlord rows with LandlordVerificationStatus IS NULL AND IsVerified = 0
        // must still be treated as PendingLandlord without matching verified landlords or non-landlord roles.
        var legacyPending = User.RegisterLocal("legacy.pending@ll.vn", "h", "Legacy Pending", UserRole.Landlord, "0911111111", null, FixedNow.AddDays(-2));
        var legacyVerified = User.RegisterLocal("legacy.verified@ll.vn", "h", "Legacy Verified", UserRole.Landlord, "0922222222", null, FixedNow.AddDays(-1));
        legacyVerified.ApproveLandlord(FixedNow);
        var student = User.RegisterLocal("legacy.student@ictu.edu.vn", "h", "Legacy Student", UserRole.Student, null, "DTC9", FixedNow);

        foreach (var u in new[] { legacyPending, legacyVerified, student })
        {
            await _repository.AddAsync(u);
        }

        // Simulate legacy rows persisted before migration 0013 backfilled LandlordVerificationStatus.
        var conn = _dbContext.CreateOpenConnection();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "UPDATE Users SET LandlordVerificationStatus = NULL WHERE Id IN (@p, @v);";
            cmd.Parameters.AddWithValue("@p", legacyPending.Id);
            cmd.Parameters.AddWithValue("@v", legacyVerified.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        var pendingPage = await _repository.ListPendingLandlordsAsync(pageNumber: 1, pageSize: 10);
        var filteredUsersPage = await _repository.ListUsersAsync(
            search: null,
            role: null,
            status: "PendingLandlord",
            utcNow: FixedNow,
            pageNumber: 1,
            pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(pendingPage.TotalCount, Is.EqualTo(1));
            Assert.That(pendingPage.Items.Select(u => u.Id).ToArray(), Is.EqualTo(new[] { legacyPending.Id }));
            Assert.That(pendingPage.Items[0].LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Pending));

            Assert.That(filteredUsersPage.TotalCount, Is.EqualTo(1));
            Assert.That(filteredUsersPage.Items.Select(u => u.Id).ToArray(), Is.EqualTo(new[] { legacyPending.Id }));
            Assert.That(filteredUsersPage.Items[0].LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Pending));
        });
    }
}
