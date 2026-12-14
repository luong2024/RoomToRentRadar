using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// US08 / T08.4 / UC-41: SQLite read model of the Admin moderation queues (<c>pending</c>,
/// <c>rereview</c>), including ordering, paging, cover thumbnail, orphan landlord and report counts.
/// </summary>
[TestFixture]
public class SqliteModerationRoomReadRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };
    private static readonly DateTime BaseTime = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private IModerationRoomReadRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(InMemorySettings);
        _repository = new SqliteModerationRoomReadRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    [Test]
    public async Task ListQueueAsync_Pending_ReturnsOnlyPendingOldestFirstWithCoverAndOrphanLandlordName()
    {
        InsertLandlord("landlord-a", "Chị Hoa");
        InsertLandlord("landlord-b", "Anh Tuấn");

        InsertRoom("room-p1", "landlord-a", ListingStatus.PendingReview, needsReReview: false, BaseTime, BaseTime);
        InsertRoom("room-p2", "landlord-b", ListingStatus.PendingReview, needsReReview: false, BaseTime.AddDays(1), BaseTime.AddDays(1));
        // Same CreatedAtUtc as room-p2: the Id tie-breaker must put room-p2 first.
        InsertRoom("room-p3", "landlord-a", ListingStatus.PendingReview, needsReReview: true, BaseTime.AddDays(1), BaseTime.AddDays(2));
        // Orphan landlord row: no Users row, so the name degrades to '' but the id is preserved.
        InsertRoom("room-orphan", "ghost-landlord", ListingStatus.PendingReview, needsReReview: false, BaseTime.AddDays(2), BaseTime.AddDays(2));

        InsertRoom("room-available", "landlord-a", ListingStatus.Available, needsReReview: false, BaseTime.AddDays(-1), BaseTime.AddDays(-1));
        InsertRoom("room-rented", "landlord-a", ListingStatus.Rented, needsReReview: true, BaseTime.AddDays(-1), BaseTime.AddDays(-1));
        InsertRoom("room-unpublished", "landlord-a", ListingStatus.Unpublished, needsReReview: true, BaseTime.AddDays(-1), BaseTime.AddDays(-1));
        InsertRoom("room-suspended", "landlord-a", ListingStatus.Suspended, needsReReview: false, BaseTime.AddDays(-1), BaseTime.AddDays(-1));
        InsertRoom("room-rejected", "landlord-a", ListingStatus.Rejected, needsReReview: false, BaseTime.AddDays(-1), BaseTime.AddDays(-1));

        // Cover = lowest SortOrder, regardless of insertion order.
        InsertPhoto("photo-p1-b", "room-p1", "thumb-p1-late", sortOrder: 2);
        InsertPhoto("photo-p1-a", "room-p1", "thumb-p1-cover", sortOrder: 0);

        var page = await _repository.ListQueueAsync(ModerationQueue.Pending, pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(4), "only PendingReview rows count");
            Assert.That(page.Items.Select(item => item.Id),
                Is.EqualTo(new[] { "room-p1", "room-p2", "room-p3", "room-orphan" }));
            Assert.That(page.Items.Select(item => item.Status), Is.All.EqualTo(ListingStatus.PendingReview));
            Assert.That(page.Items[0].CoverThumbPath, Is.EqualTo("thumb-p1-cover"), "cover = lowest SortOrder");
            Assert.That(page.Items[0].LandlordName, Is.EqualTo("Chị Hoa"));
            Assert.That(page.Items[3].LandlordId, Is.EqualTo("ghost-landlord"));
            Assert.That(page.Items[3].LandlordName, Is.Empty, "COALESCE keeps an orphan landlord name empty");
        });
    }

    [Test]
    public async Task ListQueueAsync_Pending_PagesWithTotalCountAndPageMetadata()
    {
        InsertLandlord("landlord-a", "Chị Hoa");
        InsertRoom("room-1", "landlord-a", ListingStatus.PendingReview, false, BaseTime.AddMinutes(1), BaseTime.AddMinutes(1));
        InsertRoom("room-2", "landlord-a", ListingStatus.PendingReview, false, BaseTime.AddMinutes(2), BaseTime.AddMinutes(2));
        InsertRoom("room-3", "landlord-a", ListingStatus.PendingReview, false, BaseTime.AddMinutes(3), BaseTime.AddMinutes(3));

        var firstPage = await _repository.ListQueueAsync(ModerationQueue.Pending, pageNumber: 1, pageSize: 2);
        var secondPage = await _repository.ListQueueAsync(ModerationQueue.Pending, pageNumber: 2, pageSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(firstPage.TotalCount, Is.EqualTo(3));
            Assert.That(firstPage.PageNumber, Is.EqualTo(1));
            Assert.That(firstPage.PageSize, Is.EqualTo(2));
            Assert.That(firstPage.Items.Select(item => item.Id), Is.EqualTo(new[] { "room-1", "room-2" }));
            Assert.That(secondPage.TotalCount, Is.EqualTo(3));
            Assert.That(secondPage.Items.Select(item => item.Id), Is.EqualTo(new[] { "room-3" }));
        });
    }

    [Test]
    public async Task ListQueueAsync_Rereview_OnlyFlaggedAvailableOrRentedOrderedOldestUpdated()
    {
        InsertLandlord("landlord-a", "Chị Hoa");
        var tieTime = BaseTime.AddDays(2);

        InsertRoom("room-avail-flag", "landlord-a", ListingStatus.Available, true, BaseTime.AddDays(-5), BaseTime.AddDays(1));
        InsertRoom("room-tie-a", "landlord-a", ListingStatus.Available, true, BaseTime.AddDays(-5), tieTime);
        InsertRoom("room-tie-b", "landlord-a", ListingStatus.Rented, true, BaseTime.AddDays(-5), tieTime);

        // Excluded even though the flag is set or the status looks close.
        InsertRoom("room-unpublished", "landlord-a", ListingStatus.Unpublished, true, BaseTime.AddDays(-5), BaseTime.AddDays(-1));
        InsertRoom("room-pending", "landlord-a", ListingStatus.PendingReview, true, BaseTime.AddDays(-5), BaseTime.AddDays(-1));
        InsertRoom("room-noflag", "landlord-a", ListingStatus.Available, false, BaseTime.AddDays(-5), BaseTime.AddDays(-1));
        InsertRoom("room-rejected", "landlord-a", ListingStatus.Rejected, true, BaseTime.AddDays(-5), BaseTime.AddDays(-1));
        InsertRoom("room-suspended", "landlord-a", ListingStatus.Suspended, true, BaseTime.AddDays(-5), BaseTime.AddDays(-1));

        var page = await _repository.ListQueueAsync(ModerationQueue.Rereview, pageNumber: 1, pageSize: 10);
        var firstPage = await _repository.ListQueueAsync(ModerationQueue.Rereview, pageNumber: 1, pageSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(3));
            Assert.That(page.Items.Select(item => item.Id),
                Is.EqualTo(new[] { "room-avail-flag", "room-tie-a", "room-tie-b" }),
                "LastUpdatedAtUtc ASC then Id ASC; Unpublished/PendingReview/no-flag are excluded");
            Assert.That(firstPage.Items.Select(item => item.Id), Is.EqualTo(new[] { "room-avail-flag", "room-tie-a" }));
        });
    }

    [Test]
    public async Task ListQueueAsync_OpenReportCount_CountsOnlyOpenReportsForRoom()
    {
        InsertLandlord("landlord-a", "Chị Hoa");
        InsertLandlord("reporter-1", "Sinh viên 1");
        InsertLandlord("reporter-2", "Sinh viên 2");
        InsertLandlord("reporter-3", "Sinh viên 3");
        InsertRoom("room-report", "landlord-a", ListingStatus.PendingReview, false, BaseTime, BaseTime);

        var before = await _repository.ListQueueAsync(ModerationQueue.Pending, pageNumber: 1, pageSize: 10);
        Assert.That(before.Items.Single().OpenReportCount, Is.Zero,
            "A room with no reports must report OpenReportCount = 0.");

        ExecuteSql("""
            INSERT INTO ListingReports (Id, RoomId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version) VALUES
                ('report-open-1', 'room-report', 'reporter-1', 'Scam', NULL, 'Open', '2026-12-08T01:00:00.0000000Z', 1),
                ('report-open-2', 'room-report', 'reporter-2', 'Duplicate', NULL, 'Open', '2026-12-08T01:05:00.0000000Z', 1),
                ('report-dismissed', 'room-report', 'reporter-3', 'Other', 'Checked', 'Dismissed', '2026-12-08T01:10:00.0000000Z', 2),
                ('report-action-taken', 'room-report', 'reporter-3', 'Scam', NULL, 'ActionTaken', '2026-12-08T01:15:00.0000000Z', 2);
            """);

        var after = await _repository.ListQueueAsync(ModerationQueue.Pending, pageNumber: 1, pageSize: 10);
        Assert.That(after.Items.Single().OpenReportCount, Is.EqualTo(2), "only Status = 'Open' is counted");
    }

    [Test]
    public async Task ListQueueAsync_UndefinedQueue_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _repository.ListQueueAsync((ModerationQueue)99, pageNumber: 1, pageSize: 20),
            Throws.TypeOf<DomainValidationException>().With.Message.Contains("99"));
    }

    [Test]
    public void DependencyInjection_AddSqliteDatastore_RegistersModerationRoomReadPort()
    {
        var services = new ServiceCollection();
        services.AddSqliteDatastore(InMemorySettings);

        Assert.That(
            services.Single(d => d.ServiceType == typeof(IModerationRoomReadRepository)).ImplementationType,
            Is.EqualTo(typeof(SqliteModerationRoomReadRepository)));
    }

    private void InsertLandlord(string id, string fullName)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                SsoSubjectId, PhoneNumber, StudentCode, IsVerified, FailedLoginCount,
                LockoutEndUtc, CreatedAtUtc, UpdatedAtUtc
            ) VALUES (
                @id, @email, @normalizedEmail, @fullName, NULL, 'Landlord', 'Local',
                NULL, NULL, NULL, 1, 0, NULL, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", $"{id}@example.com");
        cmd.Parameters.AddWithValue("@normalizedEmail", $"{id}@example.com".ToUpperInvariant());
        cmd.Parameters.AddWithValue("@fullName", fullName);
        cmd.Parameters.AddWithValue("@now", BaseTime.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void InsertRoom(
        string id,
        string landlordId,
        ListingStatus status,
        bool needsReReview,
        DateTime createdAtUtc,
        DateTime lastUpdatedAtUtc)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                MaxOccupants, Furnishing, AvailableFrom, AddressLine, Ward, District, Latitude, Longitude,
                ElectricityPriceVndPerKwh, WaterPriceVnd, WaterPriceUnit, InternetFeeVnd, ParkingFeeVnd,
                OtherFeesNote, Status, StatusReason, NeedsReReview, IsSafetyVerified, VerifiedAtUtc,
                VerifiedByUserId, PublishedAtUtc, LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, NULL, 'BoardingRoom', 1500000, 1500000, 20.0,
                NULL, NULL, NULL, 'Số 1', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                NULL, NULL, NULL, NULL, NULL, NULL, @status, NULL, @needsReReview, 0, NULL,
                NULL, NULL, @lastUpdatedAtUtc, @createdAtUtc, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {id}");
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@needsReReview", needsReReview ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAtUtc", createdAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@lastUpdatedAtUtc", lastUpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void InsertPhoto(string id, string roomId, string thumbPath, int sortOrder)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, 'landlord-a', 'Standard', 'image/jpeg', 1024, 400, 300,
                @thumbPath, @thumbPath, @thumbPath, @sortOrder, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@thumbPath", thumbPath);
        cmd.Parameters.AddWithValue("@sortOrder", sortOrder);
        cmd.Parameters.AddWithValue("@now", BaseTime.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void ExecuteSql(string sql)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
