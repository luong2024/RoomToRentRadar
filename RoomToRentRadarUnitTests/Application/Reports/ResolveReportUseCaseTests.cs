using RoomToRentRadar.Application.UseCases.Reports;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadarUnitTests.Application.Admin;

namespace RoomToRentRadarUnitTests.Application.Reports;

/// <summary>
/// US12 / UC-42 / BR-RPT-04 / BR-I18N-04: unit tests for <see cref="ResolveReportUseCase"/>.
/// </summary>
[TestFixture]
public class ResolveReportUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private IListingReportRepository _reports = null!;
    private IRoomRepository _rooms = null!;
    private IUserRepository _users = null!;
    private InlineUnitOfWork _unitOfWork = null!;
    private IAuditLogRepository _audit = null!;
    private INotificationRepository _notifications = null!;
    private IDeviceRegistrationRepository _devices = null!;
    private IPushNotificationPort _push = null!;
    private IClock _clock = null!;
    private ListingReport _openReport = null!;
    private Room _room = null!;
    private ResolveReportUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _reports = Substitute.For<IListingReportRepository>();
        _rooms = Substitute.For<IRoomRepository>();
        _users = Substitute.For<IUserRepository>();
        _unitOfWork = new InlineUnitOfWork();
        _audit = Substitute.For<IAuditLogRepository>();
        _notifications = Substitute.For<INotificationRepository>();
        _devices = Substitute.For<IDeviceRegistrationRepository>();
        _push = Substitute.For<IPushNotificationPort>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _openReport = ListingReport.Create("rpt-1", "room-1", "student-1", ReportReason.Scam, "Deposit scam", Now.AddHours(-3));
        _room = AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: ListingStatus.Available);

        _reports.GetByIdAsync("rpt-1", Arg.Any<CancellationToken>()).Returns(_openReport);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);
        _users.GetByIdAsync("student-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "student-1", preferredLanguage: "vi", role: UserRole.Student));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "en", role: UserRole.Landlord));
        _devices.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());

        _useCase = new ResolveReportUseCase(
            _reports, _rooms, _users, _unitOfWork, _audit, _notifications, _devices, _push, _clock);
    }

    [Test]
    public async Task ExecuteAsync_Dismissed_UpdatesReportOnly_Audits_AndNotifiesReporterOnly()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, "  Verified listing is legitimate.  ", SuspendListing: false)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(result.ResolutionNote, Is.EqualTo("Verified listing is legitimate."));
            Assert.That(result.ResolvedAtUtc, Is.EqualTo(Now));
            Assert.That(result.RoomStatus, Is.EqualTo(ListingStatus.Available));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _reports.Received(1).UpdateAsync(_openReport, Arg.Any<CancellationToken>());
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);

        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "REPORT_RESOLVED" && e.EntityType == "ListingReport" && e.EntityId == "rpt-1"),
            Arg.Any<CancellationToken>());
        await _audit.DidNotReceive().InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "LISTING_SUSPENDED"),
            Arg.Any<CancellationToken>());

        // Reporter received localized Vietnamese notification pointing at Report; landlord was NOT notified.
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "student-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.TargetType == NotificationTargetType.Report &&
                n.TargetId == "rpt-1" &&
                n.Title.Contains("Báo cáo")),
            Arg.Any<CancellationToken>());
        await _notifications.DidNotReceive().AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenWithoutSuspend_NotifiesReporterAndLandlordToReviewListing()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Please fix electricity price.", SuspendListing: false)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);

        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "student-1" && n.Type == NotificationType.ReportResolved),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.Body.Contains("Please fix electricity price.")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenWithSuspend_SuspendsRoomAtomically_WritesTwoAudits_AndNotifiesBoth()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Confirmed deposit scam listing.", SuspendListing: true)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.RoomStatus, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(_room.StatusReason, Is.EqualTo("Confirmed deposit scam listing."));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _reports.Received(1).UpdateAsync(_openReport, Arg.Any<CancellationToken>());
        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());

        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "REPORT_RESOLVED" && e.EntityType == "ListingReport" && e.EntityId == "rpt-1"),
            Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "LISTING_SUSPENDED" && e.EntityType == "Room" && e.EntityId == "room-1"),
            Arg.Any<CancellationToken>());

        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "student-1" && n.Type == NotificationType.ReportResolved),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1" && n.Type == NotificationType.ListingSuspended),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenWithSuspend_AlreadySuspendedRoom_IsIdempotentAndDoesNotReNotifyLandlord()
    {
        _room = AdminModerationTestData.NewRoom(
            id: "room-1",
            landlordId: "landlord-1",
            status: ListingStatus.Suspended,
            statusReason: "Already suspended earlier.");
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Duplicate scam report confirmed.", SuspendListing: true)));

        Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
        await _reports.Received(1).UpdateAsync(_openReport, Arg.Any<CancellationToken>());
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.DidNotReceive().InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "LISTING_SUSPENDED"),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "student-1"),
            Arg.Any<CancellationToken>());
        await _notifications.DidNotReceive().AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_DismissedWithSuspendTrue_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, "Invalid combo", SuspendListing: true))));

        Assert.That(ex!.ErrorCode is null or ProblemCodes.ValidationFailed, Is.True);
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_SuspendNoteShorterThanFiveChars_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "spam", SuspendListing: true))));

        Assert.That(ex!.ErrorCode is null or ProblemCodes.ValidationFailed, Is.True);
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [TestCase(ListingStatus.PendingReview)]
    [TestCase(ListingStatus.Rejected)]
    public async Task ExecuteAsync_SuspendUnpublishedNonLiveState_ThrowsInvalidStateTransition(ListingStatus roomStatus)
    {
        _room = AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: roomStatus);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        Assert.ThrowsAsync<InvalidStateTransitionException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Cannot suspend pending/rejected.", SuspendListing: true))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AlreadyResolvedReport_ThrowsInvalidStateTransition()
    {
        _openReport.Resolve("admin-0", ReportResolution.Dismissed, "Done earlier", Now.AddHours(-1));

        Assert.ThrowsAsync<InvalidStateTransitionException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Trying again.", SuspendListing: false))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingReport_ThrowsNotFound()
    {
        _reports.GetByIdAsync("rpt-missing", Arg.Any<CancellationToken>()).Returns((ListingReport?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-missing",
            new ResolveReportRequest(ReportResolution.Dismissed, "Not found", SuspendListing: false))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.NotFound));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AuditAndNotificationFailures_DoNotFailCommittedResolve()
    {
        _audit.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("Audit store unavailable"));
        _notifications.AddAsync(Arg.Any<Notification>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("Notification store unavailable"));

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            new ResolveReportRequest(ReportResolution.Dismissed, "Committed safely.", SuspendListing: false)));

        Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
        await _reports.Received(1).UpdateAsync(_openReport, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ListingReportWithLockUserTrue_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-1",
                new ResolveReportRequest(ReportResolution.ActionTaken, "Invalid flag for listing.", SuspendListing: false, LockUser: true))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UserReport_DismissedWithLockUserTrue_ThrowsValidationFailed()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Rude", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-u1",
                new ResolveReportRequest(ReportResolution.Dismissed, "Cannot lock on dismiss.", SuspendListing: false, LockUser: true))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_UserReport_WithSuspendListingTrue_ThrowsValidationFailed()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Rude", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-u1",
                new ResolveReportRequest(ReportResolution.ActionTaken, "Invalid suspend flag.", SuspendListing: true, LockUser: false))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_UserReport_ActionTakenWithoutLock_NotifiesReporterAndWarnsTargetUser()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Abusive chat", Now.AddHours(-2));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "First warning issued.", SuspendListing: false, LockUser: false)));

        Assert.Multiple(() =>
        {
            Assert.That(result.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(result.TargetUserId, Is.EqualTo("landlord-1"));
            Assert.That(result.RoomId, Is.Null);
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
        });

        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "student-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.TargetType == NotificationTargetType.Report &&
                n.TargetId == "rpt-u1"),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.TargetType == null &&
                n.Body.Contains("First warning issued.")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UserReport_ActionTakenWithLockUser_LocksUserAtomicallyAndWritesUserLockedAudit()
    {
        var targetUser = AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "en", role: UserRole.Landlord);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(targetUser);

        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Scam, "Scam landlord", Now.AddHours(-2));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Confirmed scammer account.", SuspendListing: false, LockUser: true)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(targetUser.IsLockedByAdmin, Is.True);
            Assert.That(targetUser.AdminLockReason, Is.EqualTo("Confirmed scammer account."));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _reports.Received(1).UpdateAsync(userReport, Arg.Any<CancellationToken>());
        await _users.Received(1).UpdateAsync(targetUser, Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "REPORT_RESOLVED" && e.EntityId == "rpt-u1"),
            Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_LOCKED" && e.EntityType == "User" && e.EntityId == "landlord-1"),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "student-1" && n.TargetType == NotificationTargetType.Report && n.TargetId == "rpt-u1"),
            Arg.Any<CancellationToken>());
        await _notifications.DidNotReceive().AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UserReport_ActionTakenWithLockUser_AlreadyLockedUser_IsIdempotent()
    {
        var targetUser = AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "en", role: UserRole.Landlord);
        targetUser.LockByAdmin("admin-0", "Locked earlier.", Now.AddHours(-5));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(targetUser);

        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Scam, "Scam", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            new ResolveReportRequest(ReportResolution.ActionTaken, "Duplicate confirmed.", SuspendListing: false, LockUser: true)));

        Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
        await _reports.Received(1).UpdateAsync(userReport, Arg.Any<CancellationToken>());
        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.DidNotReceive().InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_LOCKED"),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "student-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.TargetType == NotificationTargetType.Report &&
                n.TargetId == "rpt-u1"),
            Arg.Any<CancellationToken>());
        await _notifications.DidNotReceive().AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1"),
            Arg.Any<CancellationToken>());
    }

    // ----------------------------------------------------------------- T18.4 / US18 AC4 Push & Edge Case Tests

    [Test]
    public async Task ExecuteAsync_UserReport_MissingTargetUser_ThrowsUserNotFoundException()
    {
        var userReport = ListingReport.CreateForUser("rpt-u-missing", "ghost-user", "student-1", ReportReason.Spam, null, Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u-missing", Arg.Any<CancellationToken>()).Returns(userReport);
        _users.GetByIdAsync("ghost-user", Arg.Any<CancellationToken>()).Returns((User?)null);

        Assert.ThrowsAsync<UserNotFoundException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-u-missing",
                new ResolveReportRequest(ReportResolution.Dismissed, "User deleted", SuspendListing: false, LockUser: false))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [TestCase("en", ReportResolution.Dismissed, "Report reviewed", "dismissed")]
    [TestCase("vi", ReportResolution.Dismissed, "Báo cáo đã được xử lý", "bác bỏ")]
    [TestCase("en", ReportResolution.ActionTaken, "Report reviewed", "action was taken")]
    [TestCase("vi", ReportResolution.ActionTaken, "Báo cáo đã được xử lý", "biện pháp xử lý")]
    public async Task ExecuteAsync_UserReport_DispatchesLocalizedPushAndPrunesInvalidDeviceTokens(
        string reporterLanguage,
        ReportResolution resolution,
        string expectedTitleFragment,
        string expectedBodyFragment)
    {
        // US18 AC4 / BR-RPT-08 / BR-I18N-04: reporter push uses preferred language, TargetType=Report, TargetId=reportId, and prunes invalid tokens.
        _users.GetByIdAsync("student-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "student-1", preferredLanguage: reporterLanguage, role: UserRole.Student));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "vi", role: UserRole.Landlord));

        var userReport = ListingReport.CreateForUser("rpt-push-1", "landlord-1", "student-1", ReportReason.Harassment, "Abusive messages", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-push-1", Arg.Any<CancellationToken>()).Returns(userReport);

        _devices.ListByUserIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(
        [
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "valid-reporter-token", DevicePlatform.Android, Now.AddDays(-1)),
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "stale-reporter-token", DevicePlatform.Android, Now.AddDays(-2))
        ]);
        _devices.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(
        [
            DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "valid-target-token", DevicePlatform.Android, Now.AddDays(-1))
        ]);

        _push.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("stale-reporter-token")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(SuccessCount: 1, InvalidTokens: ["stale-reporter-token"], HasTransientFailure: false));
        _push.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("valid-target-token")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(SuccessCount: 1, InvalidTokens: Array.Empty<string>(), HasTransientFailure: false));

        await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-push-1",
            new ResolveReportRequest(resolution, "Moderation note text.", SuspendListing: false, LockUser: false)));

        await _push.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.Count == 2 && tokens.Contains("valid-reporter-token") && tokens.Contains("stale-reporter-token")),
            Arg.Is<PushMessage>(m =>
                m.Type == NotificationType.ReportResolved &&
                m.TargetType == NotificationTargetType.Report &&
                m.TargetId == "rpt-push-1" &&
                m.Title.Contains(expectedTitleFragment, StringComparison.Ordinal) &&
                m.Body.Contains(expectedBodyFragment, StringComparison.OrdinalIgnoreCase)),
            Arg.Any<CancellationToken>());

        await _devices.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.SequenceEqual(new[] { "stale-reporter-token" })),
            Arg.Any<CancellationToken>());

        if (resolution == ReportResolution.ActionTaken)
        {
            await _push.Received(1).SendAsync(
                Arg.Is<IReadOnlyList<string>>(tokens => tokens.SequenceEqual(new[] { "valid-target-token" })),
                Arg.Is<PushMessage>(m =>
                    m.Type == NotificationType.ReportResolved &&
                    m.TargetType == null &&
                    m.TargetId == null &&
                    m.Body.Contains("Moderation note text.", StringComparison.Ordinal)),
                Arg.Any<CancellationToken>());
        }
        else
        {
            await _push.DidNotReceive().SendAsync(
                Arg.Is<IReadOnlyList<string>>(tokens => tokens.Contains("valid-target-token")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>());
        }
    }
}
