using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T12.1 / US12 — <see cref="SqliteListingReportRepository"/> &amp; migration <c>0014_listing_reports.sql</c>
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

        first.Resolve("admin-1", ReportResolution.Dismissed, null, "Checked ok.", BaseTime.AddMinutes(10));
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

        copy1.Resolve("admin-1", ReportResolution.Dismissed, null, "First admin.", BaseTime.AddMinutes(5));
        await _repository.UpdateAsync(copy1);

        copy2.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Second admin.", BaseTime.AddMinutes(6));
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

        var page = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: null, pageNumber: 1, pageSize: 20);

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

        r1.Resolve("admin-1", ReportResolution.Dismissed, null, "Older resolved.", BaseTime.AddHours(1));
        await _repository.UpdateAsync(r1);

        r2.Resolve("admin-1", ReportResolution.Dismissed, null, "Newer resolved.", BaseTime.AddHours(2));
        await _repository.UpdateAsync(r2);

        var page = await _repository.ListQueueAsync(ReportStatus.Dismissed, targetType: null, reason: null, pageNumber: 1, pageSize: 20);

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
        first.Resolve("admin-1", ReportResolution.Dismissed, null, "Done", windowStart);
        await _repository.UpdateAsync(first);

        await _repository.AddAsync(ListingReport.Create("rpt-in-1", "room-1", "student-1", ReportReason.Scam, null, windowStart));
        await _repository.AddAsync(ListingReport.Create("rpt-in-2", "room-2", "student-1", ReportReason.Duplicate, null, windowEnd.AddSeconds(-1)));

        var in2 = (await _repository.GetByIdAsync("rpt-in-2"))!;
        in2.Resolve("admin-1", ReportResolution.Dismissed, null, "Done", windowEnd);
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

    [Test]
    public async Task UserReport_RoundTrip_DuplicateIndex_AndReReportAfterResolve()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Rude messages", BaseTime);
        await _repository.AddAsync(userReport);

        var loaded = await _repository.GetByIdAsync("rpt-u1");
        Assert.That(loaded, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded!.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(loaded.RoomId, Is.Null);
            Assert.That(loaded.TargetUserId, Is.EqualTo("landlord-1"));
            Assert.That(loaded.Reason, Is.EqualTo(ReportReason.Harassment));
        });

        Assert.That(await _repository.HasOpenUserReportAsync("landlord-1", "student-1"), Is.True);

        // Partial unique index UX_ListingReports_Open_User_Reporter blocks concurrent duplicate open reports.
        Assert.ThrowsAsync<AlreadyReportedException>(async () =>
            await _repository.AddAsync(ListingReport.CreateForUser("rpt-u2", "landlord-1", "student-1", ReportReason.Spam, null, BaseTime.AddMinutes(1))));

        // After resolving, same reporter may file a new report against the same user.
        loaded!.Resolve("admin-1", ReportResolution.Dismissed, null, "No evidence.", BaseTime.AddMinutes(10));
        await _repository.UpdateAsync(loaded);

        await _repository.AddAsync(ListingReport.CreateForUser("rpt-u3", "landlord-1", "student-1", ReportReason.Scam, null, BaseTime.AddMinutes(20)));
        Assert.That(await _repository.HasOpenUserReportAsync("landlord-1", "student-1"), Is.True);
    }

    [Test]
    public async Task ListQueueAsync_UserReports_FlagsHighPriorityAtThreeDistinctScamReportersAndFiltersByTargetType()
    {
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-room", "room-1", "student-1", ReportReason.Duplicate, null, BaseTime));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Scam, null, BaseTime.AddMinutes(5)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-u2", "landlord-1", "student-2", ReportReason.Scam, null, BaseTime.AddMinutes(10)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-u3", "landlord-1", "student-3", ReportReason.Scam, null, BaseTime.AddMinutes(15)));

        var userOnly = await _repository.ListQueueAsync(ReportStatus.Open, ReportTargetType.User, reason: null, pageNumber: 1, pageSize: 20);
        var listingOnly = await _repository.ListQueueAsync(ReportStatus.Open, ReportTargetType.Listing, reason: null, pageNumber: 1, pageSize: 20);
        var allOpen = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: null, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(userOnly.TotalCount, Is.EqualTo(3));
            Assert.That(userOnly.Items.All(i => i.TargetType == ReportTargetType.User && i.IsHighPriority), Is.True);
            Assert.That(userOnly.Items[0].RoomId, Is.Null);
            Assert.That(userOnly.Items[0].RoomTitle, Is.Null);
            Assert.That(userOnly.Items[0].TargetUserId, Is.EqualTo("landlord-1"));
            Assert.That(userOnly.Items[0].TargetUserName, Is.EqualTo("Chủ Trọ A"));
            Assert.That(userOnly.Items[0].TargetUserRole, Is.EqualTo(UserRole.Landlord));

            Assert.That(listingOnly.TotalCount, Is.EqualTo(1));
            Assert.That(listingOnly.Items[0].Id, Is.EqualTo("rpt-room"));

            // High-priority user reports sort ahead of older normal-priority listing report.
            Assert.That(allOpen.Items.Select(i => i.Id).ToArray(), Is.EqualTo(new[] { "rpt-u1", "rpt-u2", "rpt-u3", "rpt-room" }));
        });
    }

    [Test]
    public async Task ListByReporterAsync_EnforcesOwnershipNewestFirstFiltersAndResolutionNoteVisibility()
    {
        var r1 = ListingReport.CreateForListing("rpt-1", "room-1", "student-1", ReportReason.Scam, "Fake room", BaseTime);
        var r2 = ListingReport.CreateForUser("rpt-2", "landlord-1", "student-1", ReportReason.Harassment, "Rude", BaseTime.AddMinutes(10));
        var otherUserReport = ListingReport.CreateForUser("rpt-other", "landlord-1", "student-2", ReportReason.Spam, null, BaseTime.AddMinutes(20));

        await _repository.AddAsync(r1);
        await _repository.AddAsync(r2);
        await _repository.AddAsync(otherUserReport);

        r1.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Listing suspended.", BaseTime.AddMinutes(30));
        await _repository.UpdateAsync(r1);

        var allMine = await _repository.ListByReporterAsync("student-1", status: null, targetType: null, pageNumber: 1, pageSize: 20);
        var usersOnly = await _repository.ListByReporterAsync("student-1", status: null, targetType: ReportTargetType.User, pageNumber: 1, pageSize: 20);
        var resolvedOnly = await _repository.ListByReporterAsync("student-1", status: ReportStatus.ActionTaken, targetType: null, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(allMine.TotalCount, Is.EqualTo(2));
            Assert.That(allMine.Items.Select(i => i.Id).ToArray(), Is.EqualTo(new[] { "rpt-2", "rpt-1" }));
            Assert.That(allMine.Items[0].TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(allMine.Items[0].TargetId, Is.EqualTo("landlord-1"));
            Assert.That(allMine.Items[0].TargetSummary, Is.EqualTo("Chủ Trọ A"));
            Assert.That(allMine.Items[0].ResolutionNote, Is.Null);

            Assert.That(allMine.Items[1].TargetType, Is.EqualTo(ReportTargetType.Listing));
            Assert.That(allMine.Items[1].TargetId, Is.EqualTo("room-1"));
            Assert.That(allMine.Items[1].TargetSummary, Is.EqualTo("Phòng trọ Z115"));
            Assert.That(allMine.Items[1].ResolutionNote, Is.EqualTo("Listing suspended."));

            Assert.That(usersOnly.TotalCount, Is.EqualTo(1));
            Assert.That(usersOnly.Items[0].Id, Is.EqualTo("rpt-2"));

            Assert.That(resolvedOnly.TotalCount, Is.EqualTo(1));
            Assert.That(resolvedOnly.Items[0].Id, Is.EqualTo("rpt-1"));
        });
    }

    [Test]
    public async Task UnitOfWork_ReportResolveAndUserLock_CommitsAndRollsBackAtomically()
    {
        var userRepo = new SqliteUserRepository(_dbContext);
        var uow = new SqliteUnitOfWork(_dbContext);

        var report = ListingReport.CreateForUser("rpt-uow", "landlord-1", "student-1", ReportReason.Scam, "Scam user", BaseTime);
        await _repository.AddAsync(report);

        // Rollback case: both report update and user lock must roll back together if an error occurs later in the UoW.
        var userBefore = (await userRepo.GetByIdAsync("landlord-1"))!;
        var reportCopy = (await _repository.GetByIdAsync("rpt-uow"))!;
        userBefore.LockByAdmin("admin-1", "Confirmed scammer", BaseTime.AddMinutes(5));
        reportCopy.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed scammer", BaseTime.AddMinutes(5));

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await uow.ExecuteAsync(async innerCt =>
            {
                await _repository.UpdateAsync(reportCopy, innerCt);
                await userRepo.UpdateAsync(userBefore, innerCt);
                throw new InvalidOperationException("Simulated failure before commit");
            }));

        var afterRollbackUser = (await userRepo.GetByIdAsync("landlord-1"))!;
        var afterRollbackReport = (await _repository.GetByIdAsync("rpt-uow"))!;
        Assert.Multiple(() =>
        {
            Assert.That(afterRollbackUser.IsLockedByAdmin, Is.False);
            Assert.That(afterRollbackReport.Status, Is.EqualTo(ReportStatus.Open));
        });

        // Commit case: both persist atomically in one transaction.
        afterRollbackUser.LockByAdmin("admin-1", "Confirmed scammer", BaseTime.AddMinutes(10));
        afterRollbackReport.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed scammer", BaseTime.AddMinutes(10));

        await uow.ExecuteAsync(async innerCt =>
        {
            await _repository.UpdateAsync(afterRollbackReport, innerCt);
            await userRepo.UpdateAsync(afterRollbackUser, innerCt);
        });

        var committedUser = (await userRepo.GetByIdAsync("landlord-1"))!;
        var committedReport = (await _repository.GetByIdAsync("rpt-uow"))!;
        Assert.Multiple(() =>
        {
            Assert.That(committedUser.IsLockedByAdmin, Is.True);
            Assert.That(committedUser.AdminLockReason, Is.EqualTo("Confirmed scammer"));
            Assert.That(committedReport.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(committedReport.EnforcementAction, Is.EqualTo(ReportEnforcementAction.LockUser));
            Assert.That(committedReport.Version, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ListQueueAsync_FilterByReasonAndMismatchedTargetType_ReturnsExpectedRowsAndEmptyIntersection()
    {
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-l-scam", "room-1", "student-1", ReportReason.Scam, null, BaseTime));
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-l-dup", "room-2", "student-1", ReportReason.Duplicate, null, BaseTime.AddMinutes(1)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-u-harass", "landlord-1", "student-1", ReportReason.Harassment, "Abusive", BaseTime.AddMinutes(2)));

        var harassOnly = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: ReportReason.Harassment, pageNumber: 1, pageSize: 20);
        var scamOnly = await _repository.ListQueueAsync(ReportStatus.Open, targetType: ReportTargetType.Listing, reason: ReportReason.Scam, pageNumber: 1, pageSize: 20);
        var mismatched = await _repository.ListQueueAsync(ReportStatus.Open, targetType: ReportTargetType.Listing, reason: ReportReason.Harassment, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(harassOnly.TotalCount, Is.EqualTo(1));
            Assert.That(harassOnly.Items[0].Id, Is.EqualTo("rpt-u-harass"));
            Assert.That(scamOnly.TotalCount, Is.EqualTo(1));
            Assert.That(scamOnly.Items[0].Id, Is.EqualTo("rpt-l-scam"));
            Assert.That(mismatched.TotalCount, Is.Zero);
            Assert.That(mismatched.Items, Is.Empty);
        });
    }

    [Test]
    public async Task GetFullDetailByIdAsync_ListingReport_ReturnsListingContextAccountWideViolationsAndOpenCount()
    {
        SeedPhoto("photo-1", "room-1", "landlord-1", "rooms/room-1/thumb.jpg", sortOrder: 0);

        var priorRoomViolation = ListingReport.CreateForListing("rpt-prior-room", "room-2", "student-2", ReportReason.Scam, "Fake room 2", BaseTime.AddDays(-3));
        await _repository.AddAsync(priorRoomViolation);
        priorRoomViolation.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended earlier", BaseTime.AddDays(-2));
        await _repository.UpdateAsync(priorRoomViolation);

        var priorUserViolation = ListingReport.CreateForUser("rpt-prior-user", "landlord-1", "student-3", ReportReason.Harassment, "Rude", BaseTime.AddDays(-2));
        await _repository.AddAsync(priorUserViolation);
        priorUserViolation.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned landlord", BaseTime.AddDays(-1));
        await _repository.UpdateAsync(priorUserViolation);

        var dismissedPrior = ListingReport.CreateForListing("rpt-dismissed", "room-1", "student-3", ReportReason.Duplicate, null, BaseTime.AddDays(-1));
        await _repository.AddAsync(dismissedPrior);
        dismissedPrior.Resolve("admin-1", ReportResolution.Dismissed, null, null, BaseTime.AddHours(-12));
        await _repository.UpdateAsync(dismissedPrior);

        var current = ListingReport.CreateForListing("rpt-current", "room-1", "student-1", ReportReason.Scam, "Deposit scam", BaseTime);
        var siblingOpen = ListingReport.CreateForListing("rpt-open-2", "room-1", "student-2", ReportReason.IncorrectInformation, "Wrong rent", BaseTime.AddMinutes(5));
        await _repository.AddAsync(current);
        await _repository.AddAsync(siblingOpen);

        var detail = await _repository.GetFullDetailByIdAsync("rpt-current");

        Assert.That(detail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(detail!.Id, Is.EqualTo("rpt-current"));
            Assert.That(detail.TargetType, Is.EqualTo(ReportTargetType.Listing));
            Assert.That(detail.ViolationHistoryCount, Is.EqualTo(2));
            Assert.That(detail.OpenReportsCount, Is.EqualTo(2));
            Assert.That(detail.Version, Is.EqualTo(1));
            Assert.That(detail.Reporter.Id, Is.EqualTo("student-1"));
            Assert.That(detail.Reporter.FullName, Is.EqualTo("Sinh Viên 1"));
            Assert.That(detail.Listing, Is.Not.Null);
            Assert.That(detail.Listing!.RoomId, Is.EqualTo("room-1"));
            Assert.That(detail.Listing.CoverThumbStoragePath, Is.EqualTo("rooms/room-1/thumb.jpg"));
            Assert.That(detail.Listing.AddressDisplay, Is.EqualTo("12 Z115, Quyet Thang, TP. Thai Nguyen"));
            Assert.That(detail.Listing.LandlordId, Is.EqualTo("landlord-1"));
            Assert.That(detail.Listing.LandlordName, Is.EqualTo("Chủ Trọ A"));
            Assert.That(detail.TargetUser, Is.Null);
            Assert.That(detail.ChatSnippet, Is.Null);
        });
    }

    [Test]
    public async Task GetFullDetailByIdAsync_UserReportWithConversation_ReturnsLatest10MessagesBeforeReportChronologically()
    {
        SeedConversation("conv-1", "room-1", "student-1", "landlord-1");
        for (var i = 1; i <= 12; i++)
        {
            var sender = i % 2 == 1 ? "student-1" : "landlord-1";
            SeedMessage($"msg-{i:D2}", "conv-1", sender, $"Message {i}", BaseTime.AddMinutes(-20 + i));
        }

        SeedMessage("msg-after-1", "conv-1", "landlord-1", "After report 1", BaseTime.AddMinutes(5));
        SeedMessage("msg-after-2", "conv-1", "student-1", "After report 2", BaseTime.AddMinutes(10));

        var report = ListingReport.CreateForUser("rpt-chat", "landlord-1", "student-1", ReportReason.Harassment, "Abusive chat", BaseTime, "conv-1");
        await _repository.AddAsync(report);

        var detail = await _repository.GetFullDetailByIdAsync("rpt-chat", maxChatMessages: 10);

        Assert.That(detail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(detail!.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(detail.TargetUser, Is.Not.Null);
            Assert.That(detail.TargetUser!.UserId, Is.EqualTo("landlord-1"));
            Assert.That(detail.Listing, Is.Null);
            Assert.That(detail.ChatSnippet, Is.Not.Null);
            Assert.That(detail.ChatSnippet!.ConversationId, Is.EqualTo("conv-1"));
            Assert.That(detail.ChatSnippet.RoomId, Is.EqualTo("room-1"));
            Assert.That(detail.ChatSnippet.RoomTitle, Is.EqualTo("Phòng trọ Z115"));
            Assert.That(detail.ChatSnippet.Messages, Has.Count.EqualTo(10));
            Assert.That(detail.ChatSnippet.Messages.Select(m => m.Id).ToArray(),
                Is.EqualTo(new[] { "msg-03", "msg-04", "msg-05", "msg-06", "msg-07", "msg-08", "msg-09", "msg-10", "msg-11", "msg-12" }));
        });
    }

    [Test]
    public async Task GetFullDetailByIdAsync_MissingReport_ReturnsNull()
    {
        var detail = await _repository.GetFullDetailByIdAsync("does-not-exist");

        Assert.That(detail, Is.Null);
    }

    [Test]
    public void Migration0019_UpgradesFrom0016PreservingRowsAndEnforcingCheckConstraints()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();

        var upTo18 = SqliteMigrator.LoadEmbedded().Where(s => s.Version <= 18).ToList();
        SqliteMigrator.Migrate(connection, upTo18);

        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = """
                INSERT INTO Campuses (Id, Name, ShortName, Latitude, Longitude, IsDefault, SortOrder)
                VALUES ('ICTU', 'ICTU', 'ICTU', 21.5851, 105.8066, 1, 1);
                INSERT INTO Users (Id, Email, NormalizedEmail, PasswordHash, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, PreferredLanguage, Version) VALUES
                    ('ll-1', 'll@ex.com', 'll@ex.com', 'h', 'LL', 'Landlord', 'Local', 1, 0, '2026-12-01T00:00:00.0000000Z', '2026-12-01T00:00:00.0000000Z', 'en', 1),
                    ('st-1', 'st@ex.com', 'st@ex.com', 'h', 'ST', 'Student', 'Local', 1, 0, '2026-12-01T00:00:00.0000000Z', '2026-12-01T00:00:00.0000000Z', 'en', 1);
                INSERT INTO Rooms (Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2, AddressLine, Ward, District, Latitude, Longitude, Status, NeedsReReview, Version, CreatedAtUtc, LastUpdatedAtUtc)
                VALUES ('r-1', 'll-1', 'Room 1', 'BoardingRoom', 2000000, 2000000, 20, '1 Z115', 'Quyet Thang', 'TP. Thai Nguyen', 21.58, 105.80, 'Available', 0, 1, '2026-12-01T00:00:00.0000000Z', '2026-12-01T00:00:00.0000000Z');
                INSERT INTO Conversations (Id, RoomId, StudentId, LandlordId, CreatedAtUtc)
                VALUES ('c-1', 'r-1', 'st-1', 'll-1', '2026-12-01T00:00:00.0000000Z');
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Note, Status, CreatedAtUtc, Version)
                VALUES ('legacy-1', 'Listing', 'r-1', NULL, 'st-1', 'Scam', 'Old', 'Open', '2026-12-02T00:00:00.0000000Z', 1);
                """;
            seed.ExecuteNonQuery();
        }

        var applied = SqliteMigrator.Migrate(connection);

        Assert.That(applied, Does.Contain(19));

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT COUNT(1) FROM ListingReports WHERE Id = 'legacy-1' AND EnforcementAction IS NULL AND ConversationId IS NULL;";
            Assert.That(Convert.ToInt32(check.ExecuteScalar(), CultureInfo.InvariantCulture), Is.EqualTo(1));
        }

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
        {
            using var badConv = connection.CreateCommand();
            badConv.CommandText = """
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, ConversationId, CreatedAtUtc, Version)
                VALUES ('bad-1', 'Listing', 'r-1', NULL, 'st-1', 'Duplicate', 'Dismissed', 'c-1', '2026-12-02T01:00:00.0000000Z', 1);
                """;
            badConv.ExecuteNonQuery();
        });

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
        {
            using var badAction = connection.CreateCommand();
            badAction.CommandText = """
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, EnforcementAction, CreatedAtUtc, Version)
                VALUES ('bad-2', 'Listing', 'r-1', NULL, 'st-1', 'Duplicate', 'Dismissed', 'SuspendListing', '2026-12-02T02:00:00.0000000Z', 1);
                """;
            badAction.ExecuteNonQuery();
        });
    }

    // ----------------------------------------------------------------- T18.4 / US18 Extended SQLite & Ownership Tests

    [Test]
    public void ListingReportsTable_CheckAndForeignKeyConstraints_RejectInvalidTargetCombinations()
    {
        var now = BaseTime.ToString("O", CultureInfo.InvariantCulture);

        void ExecuteRaw(string sql)
        {
            using var lease = SqliteConnectionLease.Acquire(_dbContext);
            using var cmd = lease.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }

        Assert.Multiple(() =>
        {
            // Listing report with NULL RoomId -> CHECK failure.
            Assert.Throws<SqliteException>(() => ExecuteRaw($"""
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version)
                VALUES ('bad-1', 'Listing', NULL, NULL, 'student-1', 'Scam', 'Open', '{now}', 1);
                """));

            // Listing report with both RoomId and TargetUserId -> CHECK failure.
            Assert.Throws<SqliteException>(() => ExecuteRaw($"""
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version)
                VALUES ('bad-2', 'Listing', 'room-1', 'landlord-1', 'student-1', 'Scam', 'Open', '{now}', 1);
                """));

            // User report with NULL TargetUserId -> CHECK failure.
            Assert.Throws<SqliteException>(() => ExecuteRaw($"""
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version)
                VALUES ('bad-3', 'User', NULL, NULL, 'student-1', 'Harassment', 'Open', '{now}', 1);
                """));

            // Invalid TargetType -> CHECK failure.
            Assert.Throws<SqliteException>(() => ExecuteRaw($"""
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version)
                VALUES ('bad-4', 'InvalidType', 'room-1', NULL, 'student-1', 'Scam', 'Open', '{now}', 1);
                """));

            // Non-existent TargetUserId -> FK constraint violation.
            Assert.Throws<SqliteException>(() => ExecuteRaw($"""
                INSERT INTO ListingReports (Id, TargetType, RoomId, TargetUserId, ReporterUserId, Reason, Status, CreatedAtUtc, Version)
                VALUES ('bad-5', 'User', NULL, 'ghost-user', 'student-1', 'Harassment', 'Open', '{now}', 1);
                """));
        });
    }

    [Test]
    public async Task ListByReporterAsync_MultiUserInterleavedPaginationWithIdenticalTimestamps_IsDeterministicAndIsolated()
    {
        // BR-RPT-07: strict reporter ownership, CreatedAtUtc DESC, Id DESC deterministic tie-breaking, and combined filters.
        var t1 = BaseTime;
        var t2 = BaseTime.AddMinutes(10); // Shared timestamp across 3 rows for tie-break test.
        var t3 = BaseTime.AddMinutes(20);

        var s1A = ListingReport.CreateForListing("rpt-a", "room-1", "student-1", ReportReason.Scam, "A", t1);
        var s1B = ListingReport.CreateForUser("rpt-b", "landlord-1", "student-1", ReportReason.Harassment, "B", t2);
        var s1C = ListingReport.CreateForListing("rpt-c", "room-2", "student-1", ReportReason.Duplicate, "C", t2);
        var s1D = ListingReport.CreateForUser("rpt-d", "student-2", "student-1", ReportReason.Spam, "D", t2);
        var s1E = ListingReport.CreateForUser("rpt-e", "student-3", "student-1", ReportReason.FakeProfile, "E", t3);

        // Reports from other users (including a report targeting student-1 directly!) must never leak into student-1's history.
        var s2TargetsS1 = ListingReport.CreateForUser("rpt-other-1", "student-1", "student-2", ReportReason.Harassment, "Against s1", t3);
        var landlordTargetsS2 = ListingReport.CreateForUser("rpt-other-2", "student-2", "landlord-1", ReportReason.Spam, "From landlord", t3);

        foreach (var r in new[] { s1A, s1B, s1C, s1D, s1E, s2TargetsS1, landlordTargetsS2 })
        {
            await _repository.AddAsync(r);
        }

        s1B.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned landlord.", t3.AddMinutes(1));
        await _repository.UpdateAsync(s1B);

        s1D.Resolve("admin-1", ReportResolution.Dismissed, null, "Not spam.", t3.AddMinutes(2));
        await _repository.UpdateAsync(s1D);

        var page1 = await _repository.ListByReporterAsync("student-1", status: null, targetType: null, pageNumber: 1, pageSize: 2);
        var page2 = await _repository.ListByReporterAsync("student-1", status: null, targetType: null, pageNumber: 2, pageSize: 2);
        var page3 = await _repository.ListByReporterAsync("student-1", status: null, targetType: null, pageNumber: 3, pageSize: 2);

        var combinedFilter = await _repository.ListByReporterAsync("student-1", ReportStatus.ActionTaken, ReportTargetType.User, pageNumber: 1, pageSize: 10);
        var landlordHistory = await _repository.ListByReporterAsync("landlord-1", status: null, targetType: null, pageNumber: 1, pageSize: 10);

        Assert.Multiple(() =>
        {
            Assert.That(page1.TotalCount, Is.EqualTo(5));
            Assert.That(page1.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { "rpt-e", "rpt-d" }));
            Assert.That(page2.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { "rpt-c", "rpt-b" }));
            Assert.That(page3.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { "rpt-a" }));

            // Combined filter matches only rpt-b (ActionTaken + User) and exposes resolutionNote.
            Assert.That(combinedFilter.TotalCount, Is.EqualTo(1));
            Assert.That(combinedFilter.Items[0].Id, Is.EqualTo("rpt-b"));
            Assert.That(combinedFilter.Items[0].ResolutionNote, Is.EqualTo("Warned landlord."));

            // Target user (landlord-1) sees only reports THEY submitted (rpt-other-2), not reports filed against them or their rooms.
            Assert.That(landlordHistory.TotalCount, Is.EqualTo(1));
            Assert.That(landlordHistory.Items[0].Id, Is.EqualTo("rpt-other-2"));
        });
    }

    [Test]
    public async Task CountByReporterInWindowAsync_SharesQuotaAcrossListingAndUserReportsAndIsolatesReporters()
    {
        // BR-RPT-02: shared daily UTC+7 quota counts both Listing and User reports strictly inside [startUtc, endUtc) per reporter.
        var windowStart = new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Utc); // Dec 8 00:00 UTC+7
        var windowEnd = windowStart.AddDays(1); // Dec 9 00:00 UTC+7

        await _repository.AddAsync(ListingReport.CreateForUser("rpt-before", "student-2", "student-1", ReportReason.Spam, null, windowStart.AddSeconds(-1)));
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-in-listing", "room-1", "student-1", ReportReason.Scam, null, windowStart));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-in-user", "landlord-1", "student-1", ReportReason.Harassment, null, windowEnd.AddSeconds(-1)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-after", "student-3", "student-1", ReportReason.FakeProfile, null, windowEnd));

        // Another reporter's reports inside the same window must not count toward student-1.
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-other-user", "landlord-1", "student-2", ReportReason.Scam, null, windowStart.AddHours(2)));

        var student1Count = await _repository.CountByReporterInWindowAsync("student-1", windowStart, windowEnd);
        var student2Count = await _repository.CountByReporterInWindowAsync("student-2", windowStart, windowEnd);

        Assert.Multiple(() =>
        {
            Assert.That(student1Count, Is.EqualTo(2));
            Assert.That(student2Count, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task HasOpenReportAndHasOpenUserReport_AreIndependentAcrossTargetTypes()
    {
        // BR-RPT-02: having an Open Listing report on landlord-1's room does not block an Open User report on landlord-1.
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-room", "room-1", "student-1", ReportReason.Scam, null, BaseTime));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-user", "landlord-1", "student-1", ReportReason.Harassment, null, BaseTime.AddMinutes(1)));

        var hasRoomS1 = await _repository.HasOpenReportAsync("room-1", "student-1");
        var hasUserS1 = await _repository.HasOpenUserReportAsync("landlord-1", "student-1");
        var hasRoomS2 = await _repository.HasOpenReportAsync("room-1", "student-2");
        var hasUserS2 = await _repository.HasOpenUserReportAsync("landlord-1", "student-2");

        Assert.Multiple(() =>
        {
            Assert.That(hasRoomS1, Is.True);
            Assert.That(hasUserS1, Is.True);
            Assert.That(hasRoomS2, Is.False);
            Assert.That(hasUserS2, Is.False);
        });
    }

    [Test]
    public async Task UnitOfWork_ListingReportResolveAndRoomSuspend_CommitsAndRollsBackAtomically()
    {
        var roomRepo = new SqliteRoomRepository(_dbContext);
        var uow = new SqliteUnitOfWork(_dbContext);

        var report = ListingReport.CreateForListing("rpt-room-uow", "room-1", "student-1", ReportReason.Scam, "Scam deposit", BaseTime);
        await _repository.AddAsync(report);

        var roomBefore = (await roomRepo.GetByIdAsync("room-1"))!;
        var reportCopy = (await _repository.GetByIdAsync("rpt-room-uow"))!;
        roomBefore.Suspend("Confirmed scam listing.", BaseTime.AddMinutes(5));
        reportCopy.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing.", BaseTime.AddMinutes(5));

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await uow.ExecuteAsync(async innerCt =>
            {
                await _repository.UpdateAsync(reportCopy, innerCt);
                await roomRepo.UpdateAsync(roomBefore, innerCt);
                throw new InvalidOperationException("Simulated failure before commit");
            }));

        var afterRollbackRoom = (await roomRepo.GetByIdAsync("room-1"))!;
        var afterRollbackReport = (await _repository.GetByIdAsync("rpt-room-uow"))!;
        Assert.Multiple(() =>
        {
            Assert.That(afterRollbackRoom.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(afterRollbackRoom.Version, Is.EqualTo(1));
            Assert.That(afterRollbackReport.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(afterRollbackReport.Version, Is.EqualTo(1));
        });

        afterRollbackRoom.Suspend("Confirmed scam listing.", BaseTime.AddMinutes(10));
        afterRollbackReport.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing.", BaseTime.AddMinutes(10));

        await uow.ExecuteAsync(async innerCt =>
        {
            await _repository.UpdateAsync(afterRollbackReport, innerCt);
            await roomRepo.UpdateAsync(afterRollbackRoom, innerCt);
        });

        var committedRoom = (await roomRepo.GetByIdAsync("room-1"))!;
        var committedReport = (await _repository.GetByIdAsync("rpt-room-uow"))!;
        Assert.Multiple(() =>
        {
            Assert.That(committedRoom.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(committedRoom.StatusReason, Is.EqualTo("Confirmed scam listing."));
            Assert.That(committedRoom.Version, Is.EqualTo(2));
            Assert.That(committedReport.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(committedReport.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
            Assert.That(committedReport.Version, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task UnitOfWork_SuspendListingWithStaleRoomVersion_RollsBackListingReportAtomically()
    {
        var roomRepo = new SqliteRoomRepository(_dbContext);
        var uow = new SqliteUnitOfWork(_dbContext);

        var report = ListingReport.CreateForListing("rpt-room-stale", "room-1", "student-1", ReportReason.Scam, "Scam", BaseTime);
        await _repository.AddAsync(report);

        var freshRoom = (await roomRepo.GetByIdAsync("room-1"))!;
        var staleRoom = (await roomRepo.GetByIdAsync("room-1"))!;
        var openReport = (await _repository.GetByIdAsync("rpt-room-stale"))!;

        freshRoom.MarkRented();
        await roomRepo.UpdateAsync(freshRoom);

        staleRoom.Suspend("Confirmed scam listing.", BaseTime.AddMinutes(5));
        openReport.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing.", BaseTime.AddMinutes(5));

        Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await uow.ExecuteAsync(async innerCt =>
            {
                await _repository.UpdateAsync(openReport, innerCt);
                await roomRepo.UpdateAsync(staleRoom, innerCt);
            }));

        var reloadedReport = (await _repository.GetByIdAsync("rpt-room-stale"))!;
        var reloadedRoom = (await roomRepo.GetByIdAsync("room-1"))!;
        Assert.Multiple(() =>
        {
            Assert.That(reloadedReport.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(reloadedReport.Version, Is.EqualTo(1));
            Assert.That(reloadedRoom.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(reloadedRoom.Version, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task GetFullDetailByIdAsync_UserReportAgainstLandlord_CountsAccountWideViolationsAndExcludesSelfAfterActionTaken()
    {
        SeedUser("landlord-2", "Chủ Trọ B", "Landlord");
        SeedRoom("room-other", "landlord-2", "Phòng trọ khác", ListingStatus.Available);

        var priorRoom1 = ListingReport.CreateForListing("rpt-v-room1", "room-1", "student-1", ReportReason.Scam, "Scam 1", BaseTime.AddDays(-5));
        await _repository.AddAsync(priorRoom1);
        priorRoom1.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned 1", BaseTime.AddDays(-4));
        await _repository.UpdateAsync(priorRoom1);

        var priorRoom2 = ListingReport.CreateForListing("rpt-v-room2", "room-2", "student-2", ReportReason.Duplicate, "Dup 2", BaseTime.AddDays(-4));
        await _repository.AddAsync(priorRoom2);
        priorRoom2.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended room 2", BaseTime.AddDays(-3));
        await _repository.UpdateAsync(priorRoom2);

        var priorUser = ListingReport.CreateForUser("rpt-v-user", "landlord-1", "student-2", ReportReason.Harassment, "Abuse", BaseTime.AddDays(-3));
        await _repository.AddAsync(priorUser);
        priorUser.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Warned user", BaseTime.AddDays(-2));
        await _repository.UpdateAsync(priorUser);

        var dismissedUser = ListingReport.CreateForUser("rpt-v-dismissed", "landlord-1", "student-3", ReportReason.Spam, null, BaseTime.AddDays(-2));
        await _repository.AddAsync(dismissedUser);
        dismissedUser.Resolve("admin-1", ReportResolution.Dismissed, null, null, BaseTime.AddDays(-1));
        await _repository.UpdateAsync(dismissedUser);

        var openRoom = ListingReport.CreateForListing("rpt-v-open-room", "room-1", "student-3", ReportReason.IncorrectInformation, null, BaseTime.AddHours(-5));
        await _repository.AddAsync(openRoom);

        var otherLandlordUser = ListingReport.CreateForUser("rpt-v-other-u", "landlord-2", "student-1", ReportReason.Scam, null, BaseTime.AddDays(-2));
        await _repository.AddAsync(otherLandlordUser);
        otherLandlordUser.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Other landlord", BaseTime.AddDays(-1));
        await _repository.UpdateAsync(otherLandlordUser);

        var otherLandlordRoom = ListingReport.CreateForListing("rpt-v-other-r", "room-other", "student-1", ReportReason.Scam, null, BaseTime.AddDays(-2));
        await _repository.AddAsync(otherLandlordRoom);
        otherLandlordRoom.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Other room", BaseTime.AddDays(-1));
        await _repository.UpdateAsync(otherLandlordRoom);

        var current = ListingReport.CreateForUser("rpt-v-current", "landlord-1", "student-1", ReportReason.Harassment, "Current report", BaseTime);
        await _repository.AddAsync(current);

        var openDetail = await _repository.GetFullDetailByIdAsync("rpt-v-current");
        Assert.That(openDetail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(openDetail!.ViolationHistoryCount, Is.EqualTo(3));
            Assert.That(openDetail.OpenReportsCount, Is.EqualTo(1));
        });

        current.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Current upheld", BaseTime.AddMinutes(5));
        await _repository.UpdateAsync(current);

        var resolvedDetail = await _repository.GetFullDetailByIdAsync("rpt-v-current");
        Assert.That(resolvedDetail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(resolvedDetail!.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(resolvedDetail.ViolationHistoryCount, Is.EqualTo(3));
            Assert.That(resolvedDetail.OpenReportsCount, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task GetFullDetailByIdAsync_ChatSnippetBoundaries_HandlesEmptyMessagesExactTimestampAndIdTieBreak()
    {
        SeedConversation("conv-empty", "room-1", "student-1", "landlord-1");
        SeedMessage("m-only-after", "conv-empty", "landlord-1", "Sent after report", BaseTime.AddMinutes(1));

        var emptyChatReport = ListingReport.CreateForUser("rpt-chat-empty", "landlord-1", "student-1", ReportReason.Harassment, "Empty prior chat", BaseTime, "conv-empty");
        await _repository.AddAsync(emptyChatReport);

        var emptyDetail = await _repository.GetFullDetailByIdAsync("rpt-chat-empty", maxChatMessages: 10);
        Assert.That(emptyDetail, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(emptyDetail!.ChatSnippet, Is.Not.Null);
            Assert.That(emptyDetail.ChatSnippet!.ConversationId, Is.EqualTo("conv-empty"));
            Assert.That(emptyDetail.ChatSnippet.Messages, Is.Empty);
        });

        SeedConversation("conv-edge", "room-2", "student-2", "landlord-1");
        var tieTime = BaseTime.AddMinutes(-1);
        SeedMessage("m-tie-b", "conv-edge", "landlord-1", "Tie B", tieTime);
        SeedMessage("m-tie-a", "conv-edge", "student-2", "Tie A", tieTime);
        SeedMessage("m-exact", "conv-edge", "landlord-1", "Exact boundary", BaseTime);
        SeedMessage("m-after-1ms", "conv-edge", "landlord-1", "After 1ms", BaseTime.AddMilliseconds(1));

        var edgeReport = ListingReport.CreateForUser("rpt-chat-edge", "landlord-1", "student-2", ReportReason.Harassment, "Boundary check", BaseTime, "conv-edge");
        await _repository.AddAsync(edgeReport);

        var edgeDetail = await _repository.GetFullDetailByIdAsync("rpt-chat-edge", maxChatMessages: 10);
        Assert.That(edgeDetail, Is.Not.Null);
        Assert.That(edgeDetail!.ChatSnippet, Is.Not.Null);
        Assert.That(
            edgeDetail.ChatSnippet!.Messages.Select(m => m.Id).ToArray(),
            Is.EqualTo(new[] { "m-tie-a", "m-tie-b", "m-exact" }));
    }

    [Test]
    public async Task ListQueueAsync_MultiPageMixedTargetsAndAllStatus_MaintainsDeterministicOrdering()
    {
        var sharedTime = BaseTime.AddMinutes(5);

        await _repository.AddAsync(ListingReport.CreateForListing("rpt-norm-b", "room-2", "student-2", ReportReason.Duplicate, null, sharedTime));
        await _repository.AddAsync(ListingReport.CreateForListing("rpt-norm-a", "room-2", "student-1", ReportReason.Duplicate, null, sharedTime));

        await _repository.AddAsync(ListingReport.CreateForUser("rpt-hp-u1", "landlord-1", "student-1", ReportReason.Scam, null, BaseTime.AddMinutes(10)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-hp-u2", "landlord-1", "student-2", ReportReason.Scam, null, BaseTime.AddMinutes(11)));
        await _repository.AddAsync(ListingReport.CreateForUser("rpt-hp-u3", "landlord-1", "student-3", ReportReason.Scam, null, BaseTime.AddMinutes(12)));

        var resolvedEarly = ListingReport.CreateForListing("rpt-res-1", "room-1", "student-1", ReportReason.AlreadyRented, null, BaseTime);
        var resolvedLate = ListingReport.CreateForListing("rpt-res-2", "room-1", "student-2", ReportReason.AlreadyRented, null, BaseTime.AddMinutes(1));
        await _repository.AddAsync(resolvedEarly);
        await _repository.AddAsync(resolvedLate);

        resolvedEarly.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Earlier action", BaseTime.AddHours(1));
        await _repository.UpdateAsync(resolvedEarly);
        resolvedLate.Resolve("admin-1", ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Later action", BaseTime.AddHours(2));
        await _repository.UpdateAsync(resolvedLate);

        var openPage1 = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: null, pageNumber: 1, pageSize: 2);
        var openPage2 = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: null, pageNumber: 2, pageSize: 2);
        var openPage3 = await _repository.ListQueueAsync(ReportStatus.Open, targetType: null, reason: null, pageNumber: 3, pageSize: 2);
        var combinedOpenIds = openPage1.Items.Concat(openPage2.Items).Concat(openPage3.Items).Select(x => x.Id).ToArray();

        var resolvedPage = await _repository.ListQueueAsync(ReportStatus.ActionTaken, targetType: null, reason: null, pageNumber: 1, pageSize: 10);
        var allStatusesPage = await _repository.ListQueueAsync(status: null, targetType: null, reason: null, pageNumber: 1, pageSize: 20);

        Assert.Multiple(() =>
        {
            Assert.That(openPage1.TotalCount, Is.EqualTo(5));
            Assert.That(combinedOpenIds, Is.EqualTo(new[] { "rpt-hp-u1", "rpt-hp-u2", "rpt-hp-u3", "rpt-norm-a", "rpt-norm-b" }));
            Assert.That(resolvedPage.Items.Select(x => x.Id).ToArray(), Is.EqualTo(new[] { "rpt-res-2", "rpt-res-1" }));
            Assert.That(allStatusesPage.TotalCount, Is.EqualTo(7));
        });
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

    private void SeedPhoto(string id, string roomId, string uploadedByUserId, string thumbPath, int sortOrder)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomPhotos (
                Id, RoomId, UploadedByUserId, Kind, ContentType, SizeBytes, Width, Height,
                OriginalPath, MediumPath, ThumbPath, SortOrder, CreatedAtUtc, AttachedAtUtc
            ) VALUES (
                @id, @roomId, @uploadedBy, 'Standard', 'image/jpeg', 1024, 800, 600,
                @thumbPath, @thumbPath, @thumbPath, @sortOrder, @now, @now
            );
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@uploadedBy", uploadedByUserId);
        cmd.Parameters.AddWithValue("@thumbPath", thumbPath);
        cmd.Parameters.AddWithValue("@sortOrder", sortOrder);
        cmd.Parameters.AddWithValue("@now", BaseTime.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void SeedConversation(string id, string roomId, string studentId, string landlordId)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Conversations (Id, RoomId, StudentId, LandlordId, CreatedAtUtc)
            VALUES (@id, @roomId, @studentId, @landlordId, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@roomId", roomId);
        cmd.Parameters.AddWithValue("@studentId", studentId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@now", BaseTime.AddHours(-1).ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private void SeedMessage(string id, string conversationId, string senderId, string body, DateTime sentAtUtc)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Messages (Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc)
            VALUES (@id, @conversationId, @senderId, @clientId, @body, @sentAt);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@conversationId", conversationId);
        cmd.Parameters.AddWithValue("@senderId", senderId);
        cmd.Parameters.AddWithValue("@clientId", $"client-{id}");
        cmd.Parameters.AddWithValue("@body", body);
        cmd.Parameters.AddWithValue("@sentAt", sentAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }
}
