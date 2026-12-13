using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SqliteNotificationRepositoriesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private SqliteDbContext _dbContext = null!;
    private SqliteDeviceRegistrationRepository _deviceRepo = null!;
    private SqliteNotificationRepository _notificationRepo = null!;
    private SqliteAlertLogRepository _alertLogRepo = null!;
    private SqliteAlertMatchingReadRepository _queryRepo = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var conn = _dbContext.CreateOpenConnection();
        SeedUser(conn, "user-1", "vi");
        SeedUser(conn, "user-2", "en");
        _deviceRepo = new SqliteDeviceRegistrationRepository(_dbContext);
        _notificationRepo = new SqliteNotificationRepository(_dbContext);
        _alertLogRepo = new SqliteAlertLogRepository(_dbContext);
        _queryRepo = new SqliteAlertMatchingReadRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    private static void SeedUser(SqliteConnection conn, string userId, string preferredLanguage)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version)
            VALUES (@id, @email, @norm, 'Student', 'Student', 'Local', 1, 0, '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z', 'ICTU', @lang, 1);
            """;
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.Parameters.AddWithValue("@email", userId + "@ictu.edu.vn");
        cmd.Parameters.AddWithValue("@norm", userId.ToUpperInvariant() + "@ICTU.EDU.VN");
        cmd.Parameters.AddWithValue("@lang", preferredLanguage);
        cmd.ExecuteNonQuery();
    }

    private static void SeedRoom(SqliteConnection conn, string roomId, string status, DateTime? publishedAtUtc)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version)
            VALUES (
                @id, 'user-2', 'Phòng trọ mới gần ICTU', 'BoardingRoom', 2000000, 2000000, 20,
                '12 Z115', 'Quyết Thắng', 'TP. Thái Nguyên', 21.5855, 105.8070,
                @status, 0, 1, @publishedAt, '2026-12-01T10:00:00.0000000Z', '2026-12-01T09:00:00.0000000Z', 1);
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@status", status);
        cmd.Parameters.AddWithValue("@publishedAt", publishedAtUtc.HasValue ? publishedAtUtc.Value.ToString("O") : DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    [Test]
    public async Task DeviceRegistration_UpsertDeleteOwnedAndDeleteByToken_WorkAndEnforceAntiIdor()
    {
        var installId = Guid.NewGuid();
        var reg1 = DeviceRegistration.Create(installId, "user-1", "tok-1", DevicePlatform.Android, FixedNow);
        await _deviceRepo.UpsertAsync(reg1);

        // Refresh same InstallationId for user-1, then switch owner to user-2
        var reg2 = DeviceRegistration.Create(installId, "user-2", "tok-2", DevicePlatform.iOS, FixedNow.AddMinutes(5));
        await _deviceRepo.UpsertAsync(reg2);

        Assert.That(await _deviceRepo.ListByUserIdAsync("user-1"), Is.Empty);
        var user2Devices = await _deviceRepo.ListByUserIdAsync("user-2");
        Assert.That(user2Devices, Has.Count.EqualTo(1));
        Assert.That(user2Devices[0].PushToken, Is.EqualTo("tok-2"));

        // Anti-IDOR: user-1 cannot delete user-2's device
        await _deviceRepo.DeleteOwnedAsync(installId, "user-1");
        Assert.That(await _deviceRepo.ListByUserIdAsync("user-2"), Has.Count.EqualTo(1));

        // Delete invalid token removes it
        await _deviceRepo.DeleteByPushTokensAsync(["tok-2"]);
        Assert.That(await _deviceRepo.ListByUserIdAsync("user-2"), Is.Empty);
    }

    [Test]
    public async Task DeviceRegistration_ListByUserIdsAsync_BatchesDevicesByUserId()
    {
        await _deviceRepo.UpsertAsync(DeviceRegistration.Create(Guid.NewGuid(), "user-1", "tok-u1", DevicePlatform.Android, FixedNow));
        await _deviceRepo.UpsertAsync(DeviceRegistration.Create(Guid.NewGuid(), "user-2", "tok-u2", DevicePlatform.iOS, FixedNow));

        var byUser = await _deviceRepo.ListByUserIdsAsync(["user-1", "user-2", "user-missing"]);

        Assert.Multiple(() =>
        {
            Assert.That(byUser["user-1"].Select(d => d.PushToken), Is.EqualTo(new[] { "tok-u1" }));
            Assert.That(byUser["user-2"].Select(d => d.PushToken), Is.EqualTo(new[] { "tok-u2" }));
            Assert.That(byUser.ContainsKey("user-missing"), Is.False);
        });
    }

    [Test]
    public async Task NotificationRepository_ListAndMarkRead_ScopedByUserIdNewestFirst()
    {
        var n1 = Notification.Create("n1", "user-1", NotificationType.NewListingMatch, "T1", "B1", NotificationTargetType.Room, "r1", FixedNow.AddMinutes(-5));
        var n2 = Notification.Create("n2", "user-1", NotificationType.NewListingMatch, "T2", "B2", NotificationTargetType.Room, "r2", FixedNow);
        var nOther = Notification.Create("n3", "user-2", NotificationType.NewListingMatch, "T3", "B3", NotificationTargetType.Room, "r3", FixedNow);

        await _notificationRepo.AddAsync(n1);
        await _notificationRepo.AddAsync(n2);
        await _notificationRepo.AddAsync(nOther);

        var page = await _notificationRepo.ListByUserIdAsync("user-1", 1, 20);
        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(2));
            Assert.That(page.UnreadCount, Is.EqualTo(2));
            Assert.That(page.Items.Select(x => x.Id), Is.EqualTo(new[] { "n2", "n1" }));
        });

        // Anti-IDOR: user-2 marking n1 does not affect user-1
        await _notificationRepo.MarkReadAsync("user-2", ["n1"], markAll: false);
        Assert.That((await _notificationRepo.ListByUserIdAsync("user-1", 1, 20)).UnreadCount, Is.EqualTo(2));

        // Mark n2 read
        await _notificationRepo.MarkReadAsync("user-1", ["n2"], markAll: false);
        Assert.That((await _notificationRepo.ListByUserIdAsync("user-1", 1, 20)).UnreadCount, Is.EqualTo(1));

        // Mark all read for user-1
        await _notificationRepo.MarkReadAsync("user-1", null, markAll: true);
        Assert.That((await _notificationRepo.ListByUserIdAsync("user-1", 1, 20)).UnreadCount, Is.EqualTo(0));
        Assert.That((await _notificationRepo.ListByUserIdAsync("user-2", 1, 20)).UnreadCount, Is.EqualTo(1));
    }

    [Test]
    public async Task AlertLogAndQueryRepositories_EnforceIdempotencyCapAndSweepQueries()
    {
        var ssRepo = new SqliteSavedSearchRepository(_dbContext);
        var active = SavedSearch.Create("ss-active", "user-1", "Active", new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null), AlertState.Active, FixedNow);
        var paused = SavedSearch.Create("ss-paused", "user-2", "Paused", new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null), AlertState.Paused, FixedNow);
        await ssRepo.AddAsync(active);
        await ssRepo.AddAsync(paused);

        var conn = _dbContext.CreateOpenConnection();
        SeedRoom(conn, "room-recent", "Available", FixedNow.AddMinutes(-10));
        SeedRoom(conn, "room-old", "Available", FixedNow.AddMinutes(-45));
        SeedRoom(conn, "room-pending", "PendingReview", FixedNow.AddMinutes(-5));

        var activeList = await _queryRepo.ListActiveSavedSearchesAsync();
        Assert.That(activeList.Select(s => s.Id), Is.EqualTo(new[] { "ss-active" }));

        var recentRooms = await _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30));
        Assert.That(recentRooms, Is.EqualTo(new[] { "room-recent" }));

        var prefs = await _queryRepo.GetRecipientPreferencesAsync(["user-1", "user-2"]);
        Assert.That(prefs["user-1"].PreferredLanguage, Is.EqualTo("vi"));
        Assert.That(prefs["user-2"].PreferredLanguage, Is.EqualTo("en"));

        var firstReserve = await _alertLogRepo.TryReserveAsync(
            "ss-active", "room-recent", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var secondReserve = await _alertLogRepo.TryReserveAsync(
            "ss-active", "room-recent", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        Assert.That(firstReserve.Reserved, Is.True);
        Assert.That(firstReserve.WillPush, Is.True);
        Assert.That(secondReserve.Reserved, Is.False);
        Assert.That(await _alertLogRepo.CountPushedTodayAsync("ss-active", "2026-12-01"), Is.EqualTo(1));

        // Once logged, room-recent is no longer returned by sweep
        var afterLog = await _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30));
        Assert.That(afterLog, Is.Empty);

        // Downgrade WasPushed -> 0
        await _alertLogRepo.UpdateWasPushedAsync("ss-active", "room-recent", wasPushed: false);
        Assert.That(await _alertLogRepo.CountPushedTodayAsync("ss-active", "2026-12-01"), Is.EqualTo(0));
    }

    [Test]
    public async Task ListRecentlyPublishedRoomIds_ExcludesUnverifiedOrLockedLandlords()
    {
        var ssRepo = new SqliteSavedSearchRepository(_dbContext);
        var active = SavedSearch.Create(
            "ss-eligible", "user-1", "Active",
            new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null),
            AlertState.Active, FixedNow);
        await ssRepo.AddAsync(active);

        var conn = _dbContext.CreateOpenConnection();
        SeedRoom(conn, "room-eligible", "Available", FixedNow.AddMinutes(-5));

        using (var unverify = conn.CreateCommand())
        {
            unverify.CommandText = "UPDATE Users SET IsVerified = 0 WHERE Id = 'user-2';";
            unverify.ExecuteNonQuery();
        }

        Assert.That(await _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30)), Is.Empty,
            "BR-LST-06: an unverified landlord must not receive alert matches.");

        using (var lockUser = conn.CreateCommand())
        {
            lockUser.CommandText =
                "UPDATE Users SET IsVerified = 1, IsLockedByAdmin = 1, AdminLockReason = 'Admin lock' WHERE Id = 'user-2';";
            lockUser.ExecuteNonQuery();
        }

        Assert.That(await _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30)), Is.Empty,
            "BR-ADM-02: a locked landlord must not receive alert matches.");

        using (var unlock = conn.CreateCommand())
        {
            unlock.CommandText =
                "UPDATE Users SET IsLockedByAdmin = 0, AdminLockReason = NULL WHERE Id = 'user-2';";
            unlock.ExecuteNonQuery();
        }

        Assert.That(await _queryRepo.ListRecentlyPublishedRoomIdsAsync(FixedNow.AddMinutes(-30)),
            Is.EqualTo(new[] { "room-eligible" }));
    }

    [Test]
    public async Task AlertLogRepository_TryReserveAsync_EnforcesDailyPushCapAtomicallyAndOnConcurrency()
    {
        var ssRepo = new SqliteSavedSearchRepository(_dbContext);
        var active = SavedSearch.Create("ss-cap", "user-1", "Cap", new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null), AlertState.Active, FixedNow);
        await ssRepo.AddAsync(active);

        var conn = _dbContext.CreateOpenConnection();
        for (var i = 1; i <= 10; i++)
        {
            SeedRoom(conn, $"room-{i}", "Available", FixedNow.AddMinutes(-5));
        }

        var r1 = await _alertLogRepo.TryReserveAsync("ss-cap", "room-1", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var r2 = await _alertLogRepo.TryReserveAsync("ss-cap", "room-2", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var r3 = await _alertLogRepo.TryReserveAsync("ss-cap", "room-3", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var r4 = await _alertLogRepo.TryReserveAsync("ss-cap", "room-4", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var r4Dup = await _alertLogRepo.TryReserveAsync("ss-cap", "room-4", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-01", FixedNow);
        var nextDay = await _alertLogRepo.TryReserveAsync("ss-cap", "room-5", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-02", FixedNow.AddDays(1));

        Assert.Multiple(() =>
        {
            Assert.That(r1, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(true, true)));
            Assert.That(r2, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(true, true)));
            Assert.That(r3, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(true, true)));
            Assert.That(r4, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(true, false)));
            Assert.That(r4Dup, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(false, false)));
            Assert.That(nextDay, Is.EqualTo(new RoomToRentRadar.Ports.Outbound.Repositories.AlertReservationResult(true, true)));
        });

        var concurrentTasks = Enumerable.Range(6, 5)
            .Select(i => _alertLogRepo.TryReserveAsync("ss-cap", $"room-{i}", canAttemptPush: true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-03", FixedNow.AddDays(2)));
        var concurrentResults = await Task.WhenAll(concurrentTasks);

        Assert.Multiple(() =>
        {
            Assert.That(concurrentResults.Count(x => x.Reserved), Is.EqualTo(5));
            Assert.That(concurrentResults.Count(x => x.WillPush), Is.EqualTo(3));
        });
        Assert.That(await _alertLogRepo.CountPushedTodayAsync("ss-cap", "2026-12-03"), Is.EqualTo(3));
    }

    [Test]
    public async Task AlertLogRepository_TryReserveAsync_AcrossDistinctRepositoryInstances_EnforcesCapAtomically()
    {
        var ssRepo = new SqliteSavedSearchRepository(_dbContext);
        var active = SavedSearch.Create("ss-multi", "user-1", "Multi", new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null), AlertState.Active, FixedNow);
        await ssRepo.AddAsync(active);

        var conn = _dbContext.CreateOpenConnection();
        for (var i = 1; i <= 5; i++)
        {
            SeedRoom(conn, $"room-m-{i}", "Available", FixedNow.AddMinutes(-5));
        }

        var repoA = new SqliteAlertLogRepository(_dbContext);
        var repoB = new SqliteAlertLogRepository(_dbContext);

        var tasks = new[]
        {
            repoA.TryReserveAsync("ss-multi", "room-m-1", true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-04", FixedNow),
            repoB.TryReserveAsync("ss-multi", "room-m-2", true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-04", FixedNow),
            repoA.TryReserveAsync("ss-multi", "room-m-3", true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-04", FixedNow),
            repoB.TryReserveAsync("ss-multi", "room-m-4", true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-04", FixedNow),
            repoA.TryReserveAsync("ss-multi", "room-m-5", true, SavedSearch.MaxDailyPushesPerSearch, "2026-12-04", FixedNow)
        };
        var results = await Task.WhenAll(tasks);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(x => x.Reserved), Is.EqualTo(5));
            Assert.That(results.Count(x => x.WillPush), Is.EqualTo(3));
        });
        Assert.That(await _alertLogRepo.CountPushedTodayAsync("ss-multi", "2026-12-04"), Is.EqualTo(3));
    }

    [Test]
    public async Task Repositories_ConcurrentMixedWritesOnSharedInMemoryDb_CompleteWithoutCorruption()
    {
        var ssRepo = new SqliteSavedSearchRepository(_dbContext);
        var active = SavedSearch.Create("ss-conc", "user-1", "Concurrent", new SavedSearchCriteria("ICTU", null, 3_000_000, null, null, null, null, "distance", null), AlertState.Active, FixedNow);
        await ssRepo.AddAsync(active);

        var conn = _dbContext.CreateOpenConnection();
        for (var i = 1; i <= 8; i++)
        {
            SeedRoom(conn, $"room-c-{i}", "Available", FixedNow.AddMinutes(-5));
            await _deviceRepo.UpsertAsync(DeviceRegistration.Create(Guid.NewGuid(), "user-1", $"tok-c-{i}", DevicePlatform.Android, FixedNow));
            await _alertLogRepo.TryReserveAsync("ss-conc", $"room-c-{i}", true, 10, "2026-12-05", FixedNow);
        }

        var writeTasks = Enumerable.Range(1, 8).SelectMany(i => new Task[]
        {
            _alertLogRepo.UpdateWasPushedAsync("ss-conc", $"room-c-{i}", wasPushed: false),
            _deviceRepo.DeleteByPushTokensAsync([$"tok-c-{i}"]),
            _notificationRepo.AddAsync(Notification.Create($"n-c-{i}", "user-1", NotificationType.NewListingMatch, $"T{i}", $"B{i}", NotificationTargetType.Room, $"room-c-{i}", FixedNow))
        });

        await Task.WhenAll(writeTasks);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await _alertLogRepo.CountPushedTodayAsync("ss-conc", "2026-12-05"), Is.EqualTo(0));
            Assert.That(await _deviceRepo.ListByUserIdAsync("user-1"), Is.Empty);
            Assert.That((await _notificationRepo.ListByUserIdAsync("user-1", 1, 20)).TotalCount, Is.EqualTo(8));
        });
    }
}
