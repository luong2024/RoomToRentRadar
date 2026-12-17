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

[TestFixture]
public class ResolveReportUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
    private const string VersionOneIfMatch = "\"1\"";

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
    public async Task ExecuteAsync_DismissedWithOptionalNote_UpdatesReportOnly_Audits_AndNotifiesReporterOnly()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, Action: null, Note: "  Verified listing is legitimate.  ")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(result.EnforcementAction, Is.Null);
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
            Arg.Is<AuditLogEntry>(e => e.Action == "LISTING_SUSPENDED" || e.Action == "USER_WARNED"),
            Arg.Any<CancellationToken>());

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
    public async Task ExecuteAsync_DismissedWithNullNote_SucceedsWithNullResolutionNote()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, Action: null, Note: null)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
            Assert.That(result.EnforcementAction, Is.Null);
            Assert.That(result.ResolutionNote, Is.Null);
        });
    }

    [Test]
    public async Task ExecuteAsync_ListingWarnUser_WritesUserWarnedAuditAndNotifiesReporterAndLandlord()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Please fix electricity price.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.EnforcementAction, Is.EqualTo(ReportEnforcementAction.WarnUser));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "REPORT_RESOLVED" && e.EntityId == "rpt-1"),
            Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_WARNED" && e.EntityType == "User" && e.EntityId == "landlord-1"),
            Arg.Any<CancellationToken>());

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
    public async Task ExecuteAsync_ListingSuspend_SuspendsRoomAtomically_WritesTwoAudits_AndNotifiesBoth()
    {
        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed deposit scam listing.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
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
    public async Task ExecuteAsync_ListingSuspend_AlreadySuspendedRoom_IsIdempotentAndDoesNotReNotifyLandlord()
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
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Duplicate scam report confirmed.")));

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
    public async Task ExecuteAsync_MissingIfMatch_ThrowsIfMatchRequired()
    {
        Assert.ThrowsAsync<IfMatchRequiredException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            IfMatch: null,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null))));

        await _reports.DidNotReceiveWithAnyArgs().GetByIdAsync(default!, default);
    }

    [TestCase("W/\"1\"")]
    [TestCase("\"abc\"")]
    [TestCase("\"99\"")]
    public async Task ExecuteAsync_WeakMalformedOrStaleIfMatch_ThrowsEtagMismatch(string ifMatch)
    {
        Assert.ThrowsAsync<EtagMismatchException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            ifMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, null, null))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_StaleIfMatchOnAlreadyResolvedReport_ThrowsEtagMismatchBeforeInvalidState()
    {
        _openReport.Resolve("admin-0", ReportResolution.Dismissed, null, "Done earlier", Now.AddHours(-1));
        _openReport.AdvanceVersion();

        Assert.ThrowsAsync<EtagMismatchException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Trying again."))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_DismissedWithAction_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, ReportEnforcementAction.SuspendListing, "Invalid combo"))));

        Assert.That(ex!.ErrorCode is null or ProblemCodes.ValidationFailed, Is.True);
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenWithoutAction_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, Action: null, Note: "Missing action"))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenWithoutNote_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, Note: "   "))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_SuspendNoteShorterThanFiveChars_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "spam"))));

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
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Cannot suspend pending/rejected."))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _rooms.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_AlreadyResolvedReportWithMatchingVersion_ThrowsInvalidStateTransition()
    {
        _openReport.Resolve("admin-0", ReportResolution.Dismissed, null, "Done earlier", Now.AddHours(-1));

        Assert.ThrowsAsync<InvalidStateTransitionException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "Trying again."))));

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_MissingReport_ThrowsNotFound()
    {
        _reports.GetByIdAsync("rpt-missing", Arg.Any<CancellationToken>()).Returns((ListingReport?)null);

        var ex = Assert.ThrowsAsync<EntityNotFoundException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-missing",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Not found"))));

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
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.Dismissed, null, "Committed safely.")));

        Assert.That(result.Status, Is.EqualTo(ReportStatus.Dismissed));
        await _reports.Received(1).UpdateAsync(_openReport, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ListingReportWithLockUser_ThrowsValidationFailed()
    {
        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-1",
                VersionOneIfMatch,
                new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Invalid action for listing."))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UserReport_DismissedWithLockUser_ThrowsValidationFailed()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Rude", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-u1",
                VersionOneIfMatch,
                new ResolveReportRequest(ReportResolution.Dismissed, ReportEnforcementAction.LockUser, "Cannot lock on dismiss."))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_UserReport_WithSuspendListing_ThrowsValidationFailed()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Rude", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var ex = Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _useCase.ExecuteAsync(new ResolveReportCommand(
                "admin-1",
                "rpt-u1",
                VersionOneIfMatch,
                new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Invalid suspend action."))));

        Assert.That(ex!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public async Task ExecuteAsync_UserReport_WarnUser_WritesUserWarnedAuditAndNotifiesBoth()
    {
        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Harassment, "Abusive chat", Now.AddHours(-2));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "First warning issued.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(result.TargetUserId, Is.EqualTo("landlord-1"));
            Assert.That(result.RoomId, Is.Null);
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.EnforcementAction, Is.EqualTo(ReportEnforcementAction.WarnUser));
        });

        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_WARNED" && e.EntityType == "User" && e.EntityId == "landlord-1"),
            Arg.Any<CancellationToken>());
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
    public async Task ExecuteAsync_UserReport_LockUser_LocksUserAtomicallyAuditsAndNotifiesBoth()
    {
        var targetUser = AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "vi", role: UserRole.Landlord);
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(targetUser);

        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Scam, "Scam landlord", Now.AddHours(-2));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed scammer account.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.TargetType, Is.EqualTo(ReportTargetType.User));
            Assert.That(result.EnforcementAction, Is.EqualTo(ReportEnforcementAction.LockUser));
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
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n =>
                n.UserId == "landlord-1" &&
                n.Type == NotificationType.ReportResolved &&
                n.TargetType == null &&
                n.Title.Contains("bị khóa") &&
                n.Body.Contains("Confirmed scammer account.")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UserReport_LockUser_AlreadyLockedUser_IsIdempotent()
    {
        var targetUser = AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: "en", role: UserRole.Landlord);
        targetUser.LockByAdmin("admin-0", "Locked earlier.", Now.AddHours(-5));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(targetUser);

        var userReport = ListingReport.CreateForUser("rpt-u1", "landlord-1", "student-1", ReportReason.Scam, "Scam", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u1", Arg.Any<CancellationToken>()).Returns(userReport);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Duplicate confirmed.")));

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
                VersionOneIfMatch,
                new ResolveReportRequest(ReportResolution.Dismissed, null, "User deleted"))));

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

        var action = resolution == ReportResolution.ActionTaken ? ReportEnforcementAction.WarnUser : (ReportEnforcementAction?)null;
        await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-push-1",
            VersionOneIfMatch,
            new ResolveReportRequest(resolution, action, "Moderation note text.")));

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

    [Test]
    public async Task ExecuteAsync_UserReportLockUser_AdminTarget_ThrowsForbiddenRoleWithoutSideEffects()
    {
        var adminTarget = AdminModerationTestData.Landlord(id: "admin-target", preferredLanguage: "en", role: UserRole.Admin);
        _users.GetByIdAsync("admin-target", Arg.Any<CancellationToken>()).Returns(adminTarget);

        var userReport = ListingReport.CreateForUser("rpt-admin-target", "admin-target", "student-1", ReportReason.Harassment, "Reported before promotion", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-admin-target", Arg.Any<CancellationToken>()).Returns(userReport);

        Assert.ThrowsAsync<ForbiddenRoleException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-admin-target",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Attempt to lock admin."))));

        Assert.Multiple(() =>
        {
            Assert.That(userReport.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(adminTarget.IsLockedByAdmin, Is.False);
            Assert.That(_unitOfWork.Executions, Is.EqualTo(0));
        });

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.DidNotReceiveWithAnyArgs().InsertAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _push.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UserReportLockUser_AdminSelfLock_ThrowsForbiddenRoleWithoutSideEffects()
    {
        var selfTarget = AdminModerationTestData.Landlord(id: "admin-1", preferredLanguage: "en", role: UserRole.Landlord);
        _users.GetByIdAsync("admin-1", Arg.Any<CancellationToken>()).Returns(selfTarget);

        var userReport = ListingReport.CreateForUser("rpt-self-lock", "admin-1", "student-1", ReportReason.Scam, "Self target", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-self-lock", Arg.Any<CancellationToken>()).Returns(userReport);

        Assert.ThrowsAsync<ForbiddenRoleException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-self-lock",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Self lock attempt."))));

        Assert.Multiple(() =>
        {
            Assert.That(userReport.Status, Is.EqualTo(ReportStatus.Open));
            Assert.That(selfTarget.IsLockedByAdmin, Is.False);
            Assert.That(_unitOfWork.Executions, Is.EqualTo(0));
        });

        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _users.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);
        await _audit.DidNotReceiveWithAnyArgs().InsertAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [TestCase(ListingStatus.Rented)]
    [TestCase(ListingStatus.Unpublished)]
    public async Task ExecuteAsync_SuspendListing_OnRentedAndUnpublishedRooms_SuspendsAuditsAndNotifies(ListingStatus initialStatus)
    {
        _room = AdminModerationTestData.NewRoom(id: "room-1", landlordId: "landlord-1", status: initialStatus);
        _rooms.GetByIdAsync("room-1", Arg.Any<CancellationToken>()).Returns(_room);

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Suspended due to fraud report.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(result.EnforcementAction, Is.EqualTo(ReportEnforcementAction.SuspendListing));
            Assert.That(result.RoomStatus, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Suspended));
            Assert.That(_unitOfWork.Executions, Is.EqualTo(1));
        });

        await _rooms.Received(1).UpdateAsync(_room, Arg.Any<CancellationToken>());
        await _audit.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e =>
                e.Action == "LISTING_SUSPENDED" &&
                e.EntityType == "Room" &&
                e.EntityId == "room-1" &&
                e.DetailsJson != null &&
                e.DetailsJson.Contains(initialStatus.ToString(), StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1" && n.Type == NotificationType.ListingSuspended && n.TargetType == NotificationTargetType.Room && n.TargetId == "room-1"),
            Arg.Any<CancellationToken>());
    }

    [TestCase(ReportResolution.Dismissed, null, "vi", "en")]
    [TestCase(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, "en", "vi")]
    [TestCase(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "vi", "en")]
    public async Task ExecuteAsync_ListingReport_DispatchesLocalizedPushAndPrunesInvalidTokensForReporterAndLandlord(
        ReportResolution resolution,
        ReportEnforcementAction? action,
        string reporterLanguage,
        string landlordLanguage)
    {
        _users.GetByIdAsync("student-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "student-1", preferredLanguage: reporterLanguage, role: UserRole.Student));
        _users.GetByIdAsync("landlord-1", Arg.Any<CancellationToken>())
            .Returns(AdminModerationTestData.Landlord(id: "landlord-1", preferredLanguage: landlordLanguage, role: UserRole.Landlord));

        _devices.ListByUserIdAsync("student-1", Arg.Any<CancellationToken>()).Returns(
        [
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "rep-token-ok", DevicePlatform.Android, Now.AddDays(-1)),
            DeviceRegistration.Create(Guid.NewGuid(), "student-1", "rep-token-stale", DevicePlatform.Android, Now.AddDays(-2))
        ]);
        _devices.ListByUserIdAsync("landlord-1", Arg.Any<CancellationToken>()).Returns(
        [
            DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "ll-token-ok", DevicePlatform.Android, Now.AddDays(-1)),
            DeviceRegistration.Create(Guid.NewGuid(), "landlord-1", "ll-token-stale", DevicePlatform.Android, Now.AddDays(-2))
        ]);

        _push.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("rep-token-stale")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, ["rep-token-stale"], false));
        _push.SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("ll-token-stale")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, ["ll-token-stale"], false));

        var note = resolution == ReportResolution.ActionTaken ? "Confirmed violation on listing." : null;
        await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(resolution, action, note)));

        await _push.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(t => t.Count == 2 && t.Contains("rep-token-ok") && t.Contains("rep-token-stale")),
            Arg.Is<PushMessage>(m =>
                m.Type == NotificationType.ReportResolved &&
                m.TargetType == NotificationTargetType.Report &&
                m.TargetId == "rpt-1"),
            Arg.Any<CancellationToken>());
        await _devices.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.SequenceEqual(new[] { "rep-token-stale" })),
            Arg.Any<CancellationToken>());

        if (resolution == ReportResolution.Dismissed)
        {
            await _push.DidNotReceive().SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Contains("ll-token-ok")),
                Arg.Any<PushMessage>(),
                Arg.Any<CancellationToken>());
            await _devices.DidNotReceive().DeleteByPushTokensAsync(
                Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.Contains("ll-token-stale")),
                Arg.Any<CancellationToken>());
        }
        else
        {
            var expectedType = action == ReportEnforcementAction.SuspendListing
                ? NotificationType.ListingSuspended
                : NotificationType.ReportResolved;

            await _push.Received(1).SendAsync(
                Arg.Is<IReadOnlyList<string>>(t => t.Count == 2 && t.Contains("ll-token-ok") && t.Contains("ll-token-stale")),
                Arg.Is<PushMessage>(m =>
                    m.Type == expectedType &&
                    m.TargetType == NotificationTargetType.Room &&
                    m.TargetId == "room-1" &&
                    m.Body.Contains("Confirmed violation on listing.", StringComparison.Ordinal)),
                Arg.Any<CancellationToken>());
            await _devices.Received(1).DeleteByPushTokensAsync(
                Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.SequenceEqual(new[] { "ll-token-stale" })),
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task ExecuteAsync_ReporterNotificationFails_StillNotifiesAffectedLandlordAndTargetUser()
    {
        _notifications.AddAsync(
                Arg.Is<Notification>(n => n.UserId == "student-1"),
                Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("Reporter inbox write failed"));

        var listingResult = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing.")));

        Assert.That(listingResult.Status, Is.EqualTo(ReportStatus.ActionTaken));
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1" && n.Type == NotificationType.ListingSuspended),
            Arg.Any<CancellationToken>());

        var userReport = ListingReport.CreateForUser("rpt-u-fault", "landlord-1", "student-1", ReportReason.Harassment, "Abuse", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u-fault", Arg.Any<CancellationToken>()).Returns(userReport);

        var userResult = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u-fault",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed abuse.")));

        Assert.That(userResult.Status, Is.EqualTo(ReportStatus.ActionTaken));
        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "landlord-1" && n.Type == NotificationType.ReportResolved && n.Body.Contains("Confirmed abuse.")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_AffectedSubjectNotificationFails_DoesNotFailCommittedResolveAfterReporterNotified()
    {
        _notifications.AddAsync(
                Arg.Is<Notification>(n => n.UserId == "landlord-1"),
                Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("Landlord inbox write failed"));

        var result = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed scam listing.")));

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(_room.Status, Is.EqualTo(ListingStatus.Suspended));
        });

        await _notifications.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "student-1" && n.Type == NotificationType.ReportResolved),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_RoomUpdateConcurrencyConflict_PropagatesWithoutAuditOrNotifications()
    {
        _rooms.UpdateAsync(_room, Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new ConcurrencyConflictException("Room modified concurrently."));

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.SuspendListing, "Confirmed fraud."))));

        await _audit.DidNotReceiveWithAnyArgs().InsertAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _push.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UserUpdateConcurrencyConflict_PropagatesWithoutAuditOrNotifications()
    {
        var userReport = ListingReport.CreateForUser("rpt-u-conc", "landlord-1", "student-1", ReportReason.Scam, "Scam", Now.AddHours(-1));
        _reports.GetByIdAsync("rpt-u-conc", Arg.Any<CancellationToken>()).Returns(userReport);
        _users.UpdateAsync(Arg.Any<User>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new ConcurrencyConflictException("User modified concurrently."));

        Assert.ThrowsAsync<ConcurrencyConflictException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-u-conc",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.LockUser, "Confirmed scammer."))));

        await _audit.DidNotReceiveWithAnyArgs().InsertAsync(default!, default);
        await _notifications.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _push.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ActionTakenNoteBoundary_Accepts500CharsAndRejects501Chars()
    {
        var over500 = Assert.ThrowsAsync<DomainValidationException>(() => _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, new string('a', ListingReport.MaxResolutionNoteLength + 1)))));

        Assert.That(over500!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
        await _reports.DidNotReceiveWithAnyArgs().UpdateAsync(default!, default);

        var exact500 = await _useCase.ExecuteAsync(new ResolveReportCommand(
            "admin-1",
            "rpt-1",
            VersionOneIfMatch,
            new ResolveReportRequest(ReportResolution.ActionTaken, ReportEnforcementAction.WarnUser, new string('b', ListingReport.MaxResolutionNoteLength))));

        Assert.Multiple(() =>
        {
            Assert.That(exact500.Status, Is.EqualTo(ReportStatus.ActionTaken));
            Assert.That(exact500.ResolutionNote, Has.Length.EqualTo(ListingReport.MaxResolutionNoteLength));
        });
    }
}
