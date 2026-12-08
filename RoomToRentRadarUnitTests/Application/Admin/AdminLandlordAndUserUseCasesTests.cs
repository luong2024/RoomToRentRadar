using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Application.UseCases.Admin;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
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
}
