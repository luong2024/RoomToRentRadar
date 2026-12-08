using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Application.UseCases.Auth;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Admin;

/// <summary>
/// T19.1 (UC-40, UC-45, BR-ADM-01..04): Use case unit tests for Admin landlord verification & user lock/unlock.
/// </summary>
[TestFixture]
public class AdminLandlordAndUserUseCasesTests
{
    private static readonly DateTime FixedNow = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    private IUserRepository _userRepository = null!;
    private IAdminUserQueryRepository _queryRepository = null!;
    private IAuditLogRepository _auditLogRepository = null!;
    private INotificationRepository _notificationRepository = null!;
    private IDeviceRegistrationRepository _deviceRepository = null!;
    private IPushNotificationPort _pushPort = null!;
    private IClock _clock = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _queryRepository = Substitute.For<IAdminUserQueryRepository>();
        _auditLogRepository = Substitute.For<IAuditLogRepository>();
        _notificationRepository = Substitute.For<INotificationRepository>();
        _deviceRepository = Substitute.For<IDeviceRegistrationRepository>();
        _pushPort = Substitute.For<IPushNotificationPort>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(FixedNow);
        _deviceRepository.ListByUserIdAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<DeviceRegistration>());
        _userRepository.UpdateAsync(Arg.Any<User>(), Arg.Any<CancellationToken>())
            .Returns(callInfo =>
            {
                callInfo.Arg<User>().MarkPersisted();
                return Task.CompletedTask;
            });
    }

    [Test]
    public async Task ListPendingLandlords_ValidQuery_ReturnsMappedPageWithVersions()
    {
        var landlord = CreateLandlord("ll-1", version: 3);
        _queryRepository.ListPendingLandlordsAsync(1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<User>(new[] { landlord }, 1, 1, 20));

        var useCase = new ListPendingLandlordsUseCase(_queryRepository);
        var result = await useCase.ExecuteAsync(new ListPendingLandlordsQuery(1, 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("ll-1"));
            Assert.That(result.Items[0].Version, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task ListPendingLandlords_InvalidPaging_ThrowsDomainValidation()
    {
        var useCase = new ListPendingLandlordsUseCase(_queryRepository);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListPendingLandlordsQuery(PageNumber: 0)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListPendingLandlordsQuery(PageSize: 51)),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ApproveLandlordAdmin_HappyPath_UpdatesUserWritesAuditAndLocalizedNotification()
    {
        var landlord = CreateLandlord("ll-1", version: 2, preferredLanguage: "vi");
        _userRepository.GetByIdAsync("ll-1", Arg.Any<CancellationToken>()).Returns(landlord);

        var useCase = new ApproveLandlordAdminUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        var result = await useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-1", "\"2\""));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsVerified, Is.True);
            Assert.That(result.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Approved));
            Assert.That(result.Version, Is.EqualTo(3));
        });

        await _auditLogRepository.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "LANDLORD_APPROVED" && e.EntityType == "User" && e.EntityId == "ll-1" && e.UserId == "admin-1"),
            Arg.Any<CancellationToken>());

        await _notificationRepository.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "ll-1" && n.Type == NotificationType.LandlordApproved && n.TargetType == null && n.Title.Contains("xác minh")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ApproveLandlordAdmin_MissingOrStaleIfMatch_Throws428Or412()
    {
        var landlord = CreateLandlord("ll-1", version: 2);
        _userRepository.GetByIdAsync("ll-1", Arg.Any<CancellationToken>()).Returns(landlord);

        var useCase = new ApproveLandlordAdminUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-1", null)),
            Throws.TypeOf<IfMatchRequiredException>());

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-1", "W/\"2\"")),
            Throws.TypeOf<EtagMismatchException>());

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-1", "\"1\"")),
            Throws.TypeOf<EtagMismatchException>());
    }

    [Test]
    public async Task RejectLandlord_HappyPath_RejectsWritesAuditAndNotification_AndSurvivesAuditFailure()
    {
        var landlord = CreateLandlord("ll-2", version: 1, preferredLanguage: "en");
        _userRepository.GetByIdAsync("ll-2", Arg.Any<CancellationToken>()).Returns(landlord);
        // BR-AUD-01: audit failure must never break the committed business operation.
        _auditLogRepository.InsertAsync(Arg.Any<AuditLogEntry>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("Audit store unavailable"));

        var useCase = new RejectLandlordUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        var result = await useCase.ExecuteAsync(new RejectLandlordCommand(
            "admin-1", "ll-2", "\"1\"", new ReasonRequest("Unreachable phone")));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsVerified, Is.False);
            Assert.That(result.LandlordVerificationStatus, Is.EqualTo(LandlordVerificationStatus.Rejected));
            Assert.That(result.LandlordRejectionReason, Is.EqualTo("Unreachable phone"));
            Assert.That(result.Version, Is.EqualTo(2));
        });

        await _notificationRepository.Received(1).AddAsync(
            Arg.Is<Notification>(n => n.UserId == "ll-2" && n.Type == NotificationType.LandlordRejected && n.Body.Contains("Unreachable phone")),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ListAdminUsers_InvalidRoleOrStatus_ThrowsDomainValidation()
    {
        var useCase = new ListAdminUsersUseCase(_queryRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListAdminUsersQuery(Role: "SuperAdmin")),
            Throws.TypeOf<DomainValidationException>());

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListAdminUsersQuery(Status: "Deleted")),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task GetAdminUser_NotFound_ThrowsUserNotFound()
    {
        _userRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((User?)null);
        var useCase = new GetAdminUserUseCase(_userRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync("missing"),
            Throws.TypeOf<UserNotFoundException>());
    }

    [Test]
    public async Task LockUser_HappyPath_LocksRevokesTokensAndWritesAudit()
    {
        var student = CreateStudent("st-1", version: 4);
        student.IssueRefreshToken("tok-1", "jti-1", FixedNow, TimeSpan.FromDays(7));
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new LockUserUseCase(_userRepository, _auditLogRepository, _clock);
        var result = await useCase.ExecuteAsync(new LockUserCommand(
            "admin-1", "st-1", "\"4\"", new ReasonRequest("Spam behavior")));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsLocked, Is.True);
            Assert.That(result.IsLockedByAdmin, Is.True);
            Assert.That(result.AdminLockReason, Is.EqualTo("Spam behavior"));
            Assert.That(result.Version, Is.EqualTo(5));
            Assert.That(student.RefreshTokens.All(t => t.IsRevoked), Is.True);
        });

        await _auditLogRepository.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_LOCKED" && e.EntityId == "st-1" && e.UserId == "admin-1"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task UnlockUser_HappyPath_UnlocksAndWritesAudit()
    {
        var student = CreateStudent("st-1", version: 2, isLockedByAdmin: true, adminLockReason: "Manual lock");
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new UnlockUserUseCase(_userRepository, _auditLogRepository, _clock);
        var result = await useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-1", "\"2\""));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsLocked, Is.False);
            Assert.That(result.IsLockedByAdmin, Is.False);
            Assert.That(result.AdminLockReason, Is.Null);
            Assert.That(result.Version, Is.EqualTo(3));
        });

        await _auditLogRepository.Received(1).InsertAsync(
            Arg.Is<AuditLogEntry>(e => e.Action == "USER_UNLOCKED" && e.EntityId == "st-1" && e.UserId == "admin-1"),
            Arg.Any<CancellationToken>());
    }

    // UC-40 E1/E2 & 404: approveLandlordAdmin rejects missing user, non-landlord, and already-approved landlord.
    [Test]
    public async Task ApproveLandlordAdmin_NotFoundNonLandlordOrAlreadyApproved_ThrowsExpectedException()
    {
        var student = CreateStudent("st-1", version: 1);
        var approved = CreateLandlord("ll-ok", version: 1);
        approved.ApproveLandlord(FixedNow.AddMinutes(-5));

        _userRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((User?)null);
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);
        _userRepository.GetByIdAsync("ll-ok", Arg.Any<CancellationToken>()).Returns(approved);

        var useCase = new ApproveLandlordAdminUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "missing", "\"1\"")),
            Throws.TypeOf<UserNotFoundException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "st-1", "\"1\"")),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-ok", "\"1\"")),
            Throws.TypeOf<InvalidStateTransitionException>());
    }

    // UC-40, BR-ADM-01: push notification dispatch sends to registered devices and prunes invalid tokens.
    [Test]
    public async Task ApproveLandlordAdmin_WithRegisteredDevices_SendsPushAndPrunesInvalidTokens()
    {
        var landlord = CreateLandlord("ll-push", version: 1, preferredLanguage: "en");
        _userRepository.GetByIdAsync("ll-push", Arg.Any<CancellationToken>()).Returns(landlord);

        var device1 = DeviceRegistration.Create(Guid.NewGuid(), "ll-push", "tok-valid", DevicePlatform.Android, FixedNow);
        var device2 = DeviceRegistration.Create(Guid.NewGuid(), "ll-push", "tok-stale", DevicePlatform.Android, FixedNow);
        _deviceRepository.ListByUserIdAsync("ll-push", Arg.Any<CancellationToken>())
            .Returns(new[] { device1, device2 });
        _pushPort.SendAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<PushMessage>(), Arg.Any<CancellationToken>())
            .Returns(new PushSendResult(1, new[] { "tok-stale" }, false));

        var useCase = new ApproveLandlordAdminUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        await useCase.ExecuteAsync(new ApproveLandlordAdminCommand("admin-1", "ll-push", "\"1\""));

        await _pushPort.Received(1).SendAsync(
            Arg.Is<IReadOnlyList<string>>(tokens => tokens.Count == 2 && tokens.Contains("tok-valid") && tokens.Contains("tok-stale")),
            Arg.Is<PushMessage>(m => m.Type == NotificationType.LandlordApproved && m.TargetType == null),
            Arg.Any<CancellationToken>());
        await _deviceRepository.Received(1).DeleteByPushTokensAsync(
            Arg.Is<IReadOnlyCollection<string>>(invalid => invalid.Contains("tok-stale")),
            Arg.Any<CancellationToken>());
    }

    // UC-40 E3, BR-ADM-04: rejectLandlord enforces strong If-Match (428/412).
    [Test]
    public async Task RejectLandlord_MissingWeakOrStaleIfMatch_Throws428Or412()
    {
        var landlord = CreateLandlord("ll-2", version: 2);
        _userRepository.GetByIdAsync("ll-2", Arg.Any<CancellationToken>()).Returns(landlord);

        var useCase = new RejectLandlordUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);
        var reason = new ReasonRequest("Unreachable phone");

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-2", null, reason)),
            Throws.TypeOf<IfMatchRequiredException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-2", "W/\"2\"", reason)),
            Throws.TypeOf<EtagMismatchException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-2", "\"1\"", reason)),
            Throws.TypeOf<EtagMismatchException>());
    }

    // UC-40 E1/E2 & 400/404: rejectLandlord rejects blank/null reason, missing user, non-landlord, and already-processed landlord.
    [Test]
    public async Task RejectLandlord_InvalidReasonNotFoundNonLandlordOrProcessed_ThrowsExpectedException()
    {
        var student = CreateStudent("st-1", version: 1);
        var rejected = CreateLandlord("ll-rej", version: 1);
        rejected.RejectLandlord("Initial reason", FixedNow.AddMinutes(-5));

        _userRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((User?)null);
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);
        _userRepository.GetByIdAsync("ll-rej", Arg.Any<CancellationToken>()).Returns(rejected);

        var useCase = new RejectLandlordUseCase(
            _userRepository, _auditLogRepository, _notificationRepository, _deviceRepository, _pushPort, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-rej", "\"1\"", null)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-rej", "\"1\"", new ReasonRequest("   "))),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "missing", "\"1\"", new ReasonRequest("Bad"))),
            Throws.TypeOf<UserNotFoundException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "st-1", "\"1\"", new ReasonRequest("Bad"))),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new RejectLandlordCommand("admin-1", "ll-rej", "\"1\"", new ReasonRequest("Again"))),
            Throws.TypeOf<InvalidStateTransitionException>());
    }

    // UC-45: listAdminUsers happy path trims search, parses whitelisted role/status, and maps summaries.
    [Test]
    public async Task ListAdminUsers_ValidFilters_TrimsSearchAndReturnsMappedPage()
    {
        var student = CreateStudent("st-1", version: 3);
        _queryRepository.ListUsersAsync("student", UserRole.Student, "Active", FixedNow, 1, 20, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<User>(new[] { student }, 1, 1, 20));

        var useCase = new ListAdminUsersUseCase(_queryRepository, _clock);
        var result = await useCase.ExecuteAsync(new ListAdminUsersQuery("  student  ", "Student", "Active", 1, 20));

        Assert.Multiple(() =>
        {
            Assert.That(result.TotalCount, Is.EqualTo(1));
            Assert.That(result.Items, Has.Count.EqualTo(1));
            Assert.That(result.Items[0].Id, Is.EqualTo("st-1"));
            Assert.That(result.Items[0].Version, Is.EqualTo(3));
            Assert.That(result.Items[0].IsLocked, Is.False);
        });
    }

    // UC-45: listAdminUsers validates paging bounds and search maxLength (100).
    [Test]
    public async Task ListAdminUsers_InvalidPagingOrTooLongSearch_ThrowsDomainValidation()
    {
        var useCase = new ListAdminUsersUseCase(_queryRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListAdminUsersQuery(PageNumber: 0)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListAdminUsersQuery(PageSize: 51)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new ListAdminUsersQuery(Search: new string('s', 101))),
            Throws.TypeOf<DomainValidationException>());
    }

    // UC-45: getAdminUser happy path maps full admin detail DTO including version for ETag.
    [Test]
    public async Task GetAdminUser_ExistingUser_ReturnsMappedDetailWithVersion()
    {
        var student = CreateStudent("st-1", version: 4, isLockedByAdmin: true, adminLockReason: "Fraud");
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new GetAdminUserUseCase(_userRepository, _clock);
        var result = await useCase.ExecuteAsync("st-1");

        Assert.Multiple(() =>
        {
            Assert.That(result.Id, Is.EqualTo("st-1"));
            Assert.That(result.IsLocked, Is.True);
            Assert.That(result.IsLockedByAdmin, Is.True);
            Assert.That(result.AdminLockReason, Is.EqualTo("Fraud"));
            Assert.That(result.Version, Is.EqualTo(4));
        });
    }

    // UC-45 E3, BR-ADM-04: lockUser enforces strong If-Match (428/412).
    [Test]
    public async Task LockUser_MissingWeakOrStaleIfMatch_Throws428Or412()
    {
        var student = CreateStudent("st-1", version: 3);
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(student);

        var useCase = new LockUserUseCase(_userRepository, _auditLogRepository, _clock);
        var reason = new ReasonRequest("Spam");

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-1", null, reason)),
            Throws.TypeOf<IfMatchRequiredException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-1", "W/\"3\"", reason)),
            Throws.TypeOf<EtagMismatchException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-1", "\"2\"", reason)),
            Throws.TypeOf<EtagMismatchException>());
    }

    // UC-45 E1/E2 & 400/404: lockUser rejects blank reason, missing user, self-lock/Admin target, and already-locked user.
    [Test]
    public async Task LockUser_InvalidReasonNotFoundAdminOrAlreadyLocked_ThrowsExpectedException()
    {
        var admin = CreateAdmin("admin-1", version: 1);
        var otherAdmin = CreateAdmin("admin-2", version: 1);
        var alreadyLocked = CreateStudent("st-locked", version: 1, isLockedByAdmin: true, adminLockReason: "Old");

        _userRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((User?)null);
        _userRepository.GetByIdAsync("admin-1", Arg.Any<CancellationToken>()).Returns(admin);
        _userRepository.GetByIdAsync("admin-2", Arg.Any<CancellationToken>()).Returns(otherAdmin);
        _userRepository.GetByIdAsync("st-locked", Arg.Any<CancellationToken>()).Returns(alreadyLocked);

        var useCase = new LockUserUseCase(_userRepository, _auditLogRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-locked", "\"1\"", null)),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-locked", "\"1\"", new ReasonRequest("   "))),
            Throws.TypeOf<DomainValidationException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "missing", "\"1\"", new ReasonRequest("Spam"))),
            Throws.TypeOf<UserNotFoundException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "admin-1", "\"1\"", new ReasonRequest("Self"))),
            Throws.TypeOf<ForbiddenRoleException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "admin-2", "\"1\"", new ReasonRequest("Peer"))),
            Throws.TypeOf<ForbiddenRoleException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new LockUserCommand("admin-1", "st-locked", "\"1\"", new ReasonRequest("Again"))),
            Throws.TypeOf<InvalidStateTransitionException>());
    }

    // UC-45 E3, BR-ADM-04: unlockUser enforces strong If-Match (428/412).
    [Test]
    public async Task UnlockUser_MissingWeakOrStaleIfMatch_Throws428Or412()
    {
        var locked = CreateStudent("st-1", version: 2, isLockedByAdmin: true, adminLockReason: "Manual");
        _userRepository.GetByIdAsync("st-1", Arg.Any<CancellationToken>()).Returns(locked);

        var useCase = new UnlockUserUseCase(_userRepository, _auditLogRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-1", null)),
            Throws.TypeOf<IfMatchRequiredException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-1", "W/\"2\"")),
            Throws.TypeOf<EtagMismatchException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-1", "\"1\"")),
            Throws.TypeOf<EtagMismatchException>());
    }

    // UC-45 E2 & 404, BR-ADM-03: unlockUser rejects missing/unlocked user and unlocks auto-locked user.
    [Test]
    public async Task UnlockUser_NotFoundNotLockedAndAutoLocked_BehavesPerRule()
    {
        var active = CreateStudent("st-active", version: 1);
        var autoLocked = CreateStudent("st-auto", version: 2);
        for (var i = 0; i < User.MaxFailedLoginAttempts; i++)
        {
            autoLocked.RecordLoginFailure(FixedNow.AddMinutes(-1));
        }

        _userRepository.GetByIdAsync("missing", Arg.Any<CancellationToken>()).Returns((User?)null);
        _userRepository.GetByIdAsync("st-active", Arg.Any<CancellationToken>()).Returns(active);
        _userRepository.GetByIdAsync("st-auto", Arg.Any<CancellationToken>()).Returns(autoLocked);

        var useCase = new UnlockUserUseCase(_userRepository, _auditLogRepository, _clock);

        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "missing", "\"1\"")),
            Throws.TypeOf<UserNotFoundException>());
        await Assert.ThatAsync(
            () => useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-active", "\"1\"")),
            Throws.TypeOf<InvalidStateTransitionException>());

        var unlocked = await useCase.ExecuteAsync(new UnlockUserCommand("admin-1", "st-auto", "\"2\""));
        Assert.Multiple(() =>
        {
            Assert.That(unlocked.IsLocked, Is.False);
            Assert.That(unlocked.FailedLoginCount, Is.Zero);
            Assert.That(unlocked.LockoutEndUtc, Is.Null);
            Assert.That(unlocked.Version, Is.EqualTo(3));
        });
    }

    // BR-ADM-02: admin-locked users are blocked from password login and token refresh with AccountLockedException (403 ACCOUNT_LOCKED).
    [Test]
    public async Task AdminLockedUser_BlockedFromPasswordLoginAndTokenRefresh_ThrowsAccountLocked()
    {
        var locked = CreateStudent("st-locked", version: 2, isLockedByAdmin: true, adminLockReason: "Policy violation");
        _userRepository.GetByEmailAsync(locked.Email.Value, Arg.Any<CancellationToken>()).Returns(locked);
        _userRepository.GetByRefreshTokenHashAsync("hashed-rt", Arg.Any<CancellationToken>()).Returns(locked);

        var passwordHasher = Substitute.For<IPasswordHasherPort>();
        var jwtService = Substitute.For<IJwtTokenServicePort>();
        var securityAudit = Substitute.For<ISecurityAuditLoggerPort>();
        jwtService.ComputeTokenHash("raw-rt").Returns("hashed-rt");

        var loginUseCase = new LoginUserUseCase(_userRepository, passwordHasher, jwtService, securityAudit, _clock);
        var refreshUseCase = new RefreshTokenUseCase(_userRepository, jwtService, securityAudit, _clock);

        await Assert.ThatAsync(
            () => loginUseCase.ExecuteAsync(new LoginRequest(locked.Email.Value, "ValidPass123!")),
            Throws.TypeOf<AccountLockedException>());
        await Assert.ThatAsync(
            () => refreshUseCase.ExecuteAsync(new RefreshTokenRequest("raw-rt")),
            Throws.TypeOf<AccountLockedException>());
    }

    // BR-ADM-02: admin-locked users are also blocked from Google Sign-In with AccountLockedException (403 ACCOUNT_LOCKED).
    [Test]
    public async Task AdminLockedUser_BlockedFromGoogleLogin_ThrowsAccountLocked()
    {
        var locked = CreateStudent("st-locked-google", version: 2, isLockedByAdmin: true, adminLockReason: "Policy violation");
        var ssoLookup = Substitute.For<ISsoUserLookupRepository>();
        var googleVerifier = Substitute.For<IGoogleIdTokenVerifierPort>();
        var jwtService = Substitute.For<IJwtTokenServicePort>();
        var securityAudit = Substitute.For<ISecurityAuditLoggerPort>();

        googleVerifier.VerifyIdTokenAsync("valid-google-id-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload(
                Email: locked.Email.Value,
                EmailVerified: true,
                FullName: locked.FullName,
                SubjectId: "google-sub-locked-1",
                HostedDomain: "ictu.edu.vn",
                IsIctuHostedDomain: true,
                SuggestedStudentCode: locked.StudentCode));
        ssoLookup.GetBySsoSubjectIdAsync("google-sub-locked-1", Arg.Any<CancellationToken>())
            .Returns(locked);

        var googleLoginUseCase = new LoginWithGoogleUseCase(
            _userRepository,
            ssoLookup,
            googleVerifier,
            jwtService,
            securityAudit,
            _clock);

        var ex = Assert.ThrowsAsync<AccountLockedException>(async () =>
            await googleLoginUseCase.ExecuteAsync(new GoogleLoginRequest("valid-google-id-token")));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.IsLockedByAdmin, Is.True);
            Assert.That(ex.LockReason, Is.EqualTo("Policy violation"));
        });

        await _userRepository.DidNotReceive().UpdateAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    private static User CreateLandlord(string id, int version = 1, string preferredLanguage = "en") =>
        User.Reconstitute(
            id: id,
            email: $"{id}@example.com",
            fullName: "Pending Landlord",
            passwordHash: "hash",
            role: UserRole.Landlord,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: "0912345678",
            studentCode: null,
            isVerified: false,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow.AddDays(-2),
            updatedAtUtc: FixedNow.AddDays(-2),
            preferredLanguage: preferredLanguage,
            version: version,
            landlordVerificationStatus: LandlordVerificationStatus.Pending);

    private static User CreateStudent(
        string id,
        int version = 1,
        bool isLockedByAdmin = false,
        string? adminLockReason = null) =>
        User.Reconstitute(
            id: id,
            email: $"{id}@ictu.edu.vn",
            fullName: "Student User",
            passwordHash: "hash",
            role: UserRole.Student,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: "DTC22001",
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow.AddDays(-5),
            updatedAtUtc: FixedNow.AddDays(-5),
            version: version,
            isLockedByAdmin: isLockedByAdmin,
            adminLockReason: adminLockReason,
            adminLockedAtUtc: isLockedByAdmin ? FixedNow.AddDays(-1) : null);

    private static User CreateAdmin(string id, int version = 1) =>
        User.Reconstitute(
            id: id,
            email: $"{id}@ictu.edu.vn",
            fullName: "Admin User",
            passwordHash: "hash",
            role: UserRole.Admin,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: FixedNow.AddDays(-10),
            updatedAtUtc: FixedNow.AddDays(-10),
            version: version);
}
