using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T12.1 / US12 — <see cref="SqliteListingReportRepository"/> &amp; migration <c>0013_listing_reports.sql</c>
/// tests (BR-RPT-01..05, partial unique index, optimistic concurrency, dynamic high-priority SQL sorting).
/// </summary>
[TestFixture]
public class SqliteListingReportRepositoryTests
{
    private static readonly DateTime BaseTime = new(2026, 12, 8, 1, 0, 0, DateTimeKind.Utc);

    private SqliteDbContext _dbContext = null!;
    private SqliteListingReportRepository _repository = null!;

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = false,
            SeedExtendedDemoData = false
        });
        _repository = new SqliteListingReportRepository(_dbContext);

        SeedUser("landlord-1", "Chủ Trọ A", "Landlord");
        SeedUser("student-1", "Sinh Viên 1", "Student");
        SeedUser("student-2", "Sinh Viên 2", "Student");
        SeedUser("student-3", "Sinh Viên 3", "Student");
        SeedUser("admin-1", "Quản Trị", "Admin");
        SeedRoom("room-1", "landlord-1", "Phòng trọ Z115", ListingStatus.Available);
        SeedRoom("room-2", "landlord-1", "Phòng trọ Tân Thịnh", ListingStatus.Available);
    }

    [TearDown]
    public void TearDown()
    {
        _dbContext.Dispose();
    }

    [Test]
    public async Task AddAndGetById_RoundTripsAggregateFields()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Other, "Sai giá thuê", BaseTime);

        await _repository.AddAsync(report);
        var loaded = await _repository.GetByIdAsync("rpt-1");

        Assert.That(loaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded!.Id, Is.EqualTo("rpt-1"));
            Assert.That(loaded.RoomId, Is.EqualTo("room-1"));
            Assert.That(loaded.ReporterUserId, Is.EqualTo("student-1"));
            Assert.That(loaded.Reason, Is.EqualTo(ReportReason.Other));
            Assert.That(loaded.Note, Is.EqualTo("Sai giá thuê"));
            Assert.That(loaded.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(loaded.Version, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AddAsync_DuplicateOpenForSameRoomAndReporter_ThrowsAlreadyReportedException()
    {
        await _repository.AddAsync(ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Scam, null, BaseTime));

        Assert.ThrowsAsync<AlreadyReportedException>(async () =>
            await _repository.AddAsync(ListingReport.Create("rpt-2", "room-1", "student-1", ReportReason.Duplicate, null, BaseTime.AddMinutes(5))));
    }

    [Test]
    public async Task AddAsync_AfterPreviousReportResolved_AllowsNewOpenReportForSameUserAndRoom()
    {
        var first = ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Scam, null, BaseTime);
        await _repository.AddAsync(first);

        first.Resolve("admin-1", ReportResolution.Dismissed, "Checked ok.", BaseTime.AddMinutes(10));
        await _repository.UpdateAsync(first);

        var second = ListingReport.Create("rpt-2", "room-1", "student-1", ReportReason.AlreadyRented, null, BaseTime.AddMinutes(20));
        await _repository.AddAsync(second);

        Assert.That(await _repository.HasOpenReportAsync("room-1", "student-1"), Is.True);
        Assert.That(first.Version, Is.EqualTo(2));
    }

    [Test]
    public async Task UpdateAsync_StaleVersion_ThrowsConcurrencyConflictException()
    {
        var report = ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Scam, null, BaseTime);
        await _repository.AddAsync(report);

        var copy1 = (await _repository.GetByIdAsync("rpt-1"))!;
        var copy2 = (await _repository.GetByIdAsync("rpt-1"))!;

        copy1.Resolve("admin-1", ReportResolution.Dismissed, "First admin.", BaseTime.AddMinutes(5));
        await _repository.UpdateAsync(copy1);

        copy2.Resolve("admin-1", ReportResolution.ActionTaken, "Second admin.", BaseTime.AddMinutes(6));
        Assert.ThrowsAsync<ConcurrencyConflictException>(async () => await _repository.UpdateAsync(copy2));
    }

    [Test]
    public async Task ListQueueAsync_OpenQueue_FlagsHighPriorityAtThreeDistinctScamReportersAndSortsHighPriorityFirst()
    {
        // Older non-high-priority report on room-2
        await _repository.AddAsync(ListingReport.Create("rpt-older", "room-2", "student-1", ReportReason.Duplicate, null, BaseTime));

        // 3 distinct Open Scam reports on room-1 created later -> High Priority (BR-RPT-05)
        await _repository.AddAsync(ListingReport.Create("rpt-scam-1", "room-1", "student-1", ReportReason.Scam, null, BaseTime.AddMinutes(10)));
        await _repository.AddAsync(ListingReport.Create("rpt-scam-2", "room-1", "student-2", ReportReason.Scam, null, BaseTime.AddMinutes(20)));
        await _repository.AddAsync(ListingReport.Create("rpt-scam-3", "room-1", "student-3", ReportReason.Scam, null, BaseTime.AddMinutes(30)));

        var page = await _repository.ListQueueAsync(ReportStatus.Open, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(4));
            Assert.That(
                page.Items.Select(item => item.Id).ToArray(),
                Is.EqualTo(new[] { "rpt-scam-1", "rpt-scam-2", "rpt-scam-3", "rpt-older" }));
            Assert.That(page.Items[0].IsHighPriority, Is.True);
            Assert.That(page.Items[0].RoomTitle, Is.EqualTo("Phòng trọ Z115"));
            Assert.That(page.Items[0].RoomStatus, Is.EqualTo(ListingStatus.Available));
            Assert.That(page.Items[0].ReporterName, Is.EqualTo("Sinh Viên 1"));
            Assert.That(page.Items[3].IsHighPriority, Is.False);
        });
    }

    [Test]
    public async Task ListQueueAsync_ResolvedQueue_SortsNewestResolvedFirstAndMarksHighPriorityFalse()
    {
        var r1 = ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Scam, null, BaseTime);
        var r2 = ListingReport.Create("rpt-2", "room-1", "student-2", ReportReason.Scam, null, BaseTime.AddMinutes(1));
        await _repository.AddAsync(r1);
        await _repository.AddAsync(r2);

        r1.Resolve("admin-1", ReportResolution.Dismissed, "Older resolved.", BaseTime.AddHours(1));
        await _repository.UpdateAsync(r1);

        r2.Resolve("admin-1", ReportResolution.Dismissed, "Newer resolved.", BaseTime.AddHours(2));
        await _repository.UpdateAsync(r2);

        var page = await _repository.ListQueueAsync(ReportStatus.Dismissed, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(page.Items.Select(item => item.Id).ToArray(), Is.EqualTo(new[] { "rpt-2", "rpt-1" }));
            Assert.That(page.Items.All(item => !item.IsHighPriority), Is.True);
        });
    }

    [Test]
    public async Task CountByReporterInWindowAsync_CountsStrictlyInsideHalfOpenInterval()
    {
        var windowStart = new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc);
        var windowEnd = windowStart.AddDays(1);

        // Before window (excluded)
        await _repository.AddAsync(ListingReport.Create("rpt-before", "room-1", "student-1", ReportReason.Scam, null, windowStart.AddSeconds(-1)));
        // Mark first resolved so student-1 can report again
        var first = (await _repository.GetByIdAsync("rpt-before"))!;
        first.Resolve("admin-1", ReportResolution.Dismissed, "Done", windowStart);
        await _repository.UpdateAsync(first);

        // Inside window (included)
        await _repository.AddAsync(ListingReport.Create("rpt-in-1", "room-1", "student-1", ReportReason.Scam, null, windowStart));
        await _repository.AddAsync(ListingReport.Create("rpt-in-2", "room-2", "student-1", ReportReason.Duplicate, null, windowEnd.AddSeconds(-1)));

        // At exact end (excluded)
        var in2 = (await _repository.GetByIdAsync("rpt-in-2"))!;
        in2.Resolve("admin-1", ReportResolution.Dismissed, "Done", windowEnd);
        await _repository.UpdateAsync(in2);
        await _repository.AddAsync(ListingReport.Create("rpt-after", "room-2", "student-1", ReportReason.Duplicate, null, windowEnd));

        var count = await _repository.CountByReporterInWindowAsync("student-1", windowStart, windowEnd);

        Assert.That(count, Is.EqualTo(2));
    }

    [Test]
    public void DependencyInjection_AddSqliteDatastore_RegistersListingReportRepository()
    {
        var services = new ServiceCollection();
        services.AddSqliteDatastore(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = false
        });
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.That(scope.ServiceProvider.GetRequiredService<IListingReportRepository>(), Is.InstanceOf<SqliteListingReportRepository>());
    }

    // ----------------------------------------------------------------- helpers

    private void SeedUser(string id, string fullName, string role)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, PasswordHash, FullName, Role, AuthProvider, IsVerified,
                FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, PreferredLanguage, Version
            ) VALUES (
                @id, @email, @normalizedEmail, 'hash', @fullName, @role, 'Local', 1,
                0, @now, @now, 'en', 1
            );
            """;
        var email = $"{id}@example.com";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@email", email);
        cmd.Parameters.AddWithValue("@normalizedEmail", email.ToLowerInvariant());
        cmd.Parameters.AddWithValue("@fullName", fullName);
        cmd.Parameters.AddWithValue("@role", role);
        cmd.Parameters.AddWithValue("@now", BaseTime.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void SeedRoom(string id, string landlordId, string title, ListingStatus status)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, Version, CreatedAtUtc, LastUpdatedAtUtc
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', 2000000, 2000000, 20.0,
                '12 Z115', 'Quyet Thang', 'TP. Thai Nguyen', 21.5851, 105.8066,
                @status, 0, 1, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", title);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", BaseTime.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
