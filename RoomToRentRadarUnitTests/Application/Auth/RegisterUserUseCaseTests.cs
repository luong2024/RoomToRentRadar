using RoomToRentRadar.Application.UseCases.Auth;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadarUnitTests.Application.Auth;

[TestFixture]
public class RegisterUserUseCaseTests
{
    private IUserRepository _userRepository = null!;
    private IPendingEmailRegistrationRepository _pendingRepository = null!;
    private IPasswordHasherPort _passwordHasher = null!;
    private IEmailSenderPort _emailSender = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private RegisterUserUseCase _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _pendingRepository = Substitute.For<IPendingEmailRegistrationRepository>();
        _passwordHasher = Substitute.For<IPasswordHasherPort>();
        _emailSender = Substitute.For<IEmailSenderPort>();
        _auditLogger = Substitute.For<ISecurityAuditLoggerPort>();
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(_ => DateTime.UtcNow);
        _unitOfWork.ExecuteAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.Arg<Func<CancellationToken, Task>>()(ci.Arg<CancellationToken>()));

        _sut = new RegisterUserUseCase(
            _userRepository,
            _pendingRepository,
            _passwordHasher,
            _emailSender,
            _auditLogger,
            _unitOfWork,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_ValidStudentRegistration_HashesPasswordAndCreatesVerifiedStudent()
    {
        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);
        _passwordHasher.HashPassword("StrongPass123").Returns("pbkdf2-hashed-password");

        var request = new RegisterUserRequest(
            Email: "Student@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Nguyen Van Sinh Vien",
            Role: "Student",
            PhoneNumber: "0912345678",
            StudentCode: "DTC225180",
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion);

        var result = await _sut.ExecuteAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.Email, Is.EqualTo("student@ictu.edu.vn"));
            Assert.That(result.RequiresEmailVerification, Is.True);
            Assert.That(result.ExpiresInSeconds, Is.EqualTo((int)PendingEmailRegistration.DefaultExpiry.TotalSeconds));
            Assert.That(result.ResendCooldownSeconds, Is.EqualTo(PendingEmailRegistration.ResendCooldownSeconds));
        });

        _passwordHasher.Received(1).HashPassword("StrongPass123");
        await _emailSender.Received(1).SendEmailVerificationOtpAsync(
            "student@ictu.edu.vn", "Nguyen Van Sinh Vien", Arg.Is<string>(c => c.Length == 6),
            PendingEmailRegistration.DefaultExpiryMinutes, User.DefaultPreferredLanguage, Arg.Any<CancellationToken>());
        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _pendingRepository.Received(1).AddAsync(
            Arg.Is<PendingEmailRegistration>(p =>
                p.Role == UserRole.Student &&
                p.TermsVersion == User.CurrentTermsVersion &&
                p.PasswordHash == "pbkdf2-hashed-password"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ValidLandlordRegistration_CreatesUnverifiedLandlordWaitingAdminApproval()
    {
        _userRepository.ExistsByEmailAsync("landlord@gmail.com", Arg.Any<CancellationToken>()).Returns(false);
        _passwordHasher.HashPassword("StrongPass123").Returns("pbkdf2-hashed-password");

        var request = new RegisterUserRequest(
            Email: "landlord@gmail.com",
            Password: "StrongPass123",
            FullName: "Tran Thi Chu Tro",
            Role: "Landlord",
            PhoneNumber: "0987654321",
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion);

        var result = await _sut.ExecuteAsync(request);

        Assert.Multiple(() =>
        {
            Assert.That(result.Email, Is.EqualTo("landlord@gmail.com"));
            Assert.That(result.RequiresEmailVerification, Is.True);
        });

        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
        await _pendingRepository.Received(1).AddAsync(
            Arg.Is<PendingEmailRegistration>(p => p.Role == UserRole.Landlord && p.PhoneNumber == "0987654321"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_DuplicateEmail_ThrowsDuplicateEmailException()
    {
        _userRepository.ExistsByEmailAsync("existing@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(true);

        var request = new RegisterUserRequest(
            Email: "EXISTING@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Duplicate User",
            Role: "Student",
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion);

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<DuplicateEmailException>());
    }

    [Test]
    public async Task ExecuteAsync_AdminRoleSelfRegistration_ThrowsForbiddenRoleException()
    {
        var request = new RegisterUserRequest(
            Email: "hacker@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Fake Admin",
            Role: "Admin");

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<ForbiddenRoleException>());
    }

    [Test]
    public async Task ExecuteAsync_InvalidRoleIntegerString_ThrowsDomainValidationException()
    {
        var request = new RegisterUserRequest(
            Email: "attacker@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Attacker",
            Role: "999");

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_LandlordMissingPhoneNumber_ThrowsDomainValidationException()
    {
        _userRepository.ExistsByEmailAsync("landlord@gmail.com", Arg.Any<CancellationToken>()).Returns(false);
        _passwordHasher.HashPassword("StrongPass123").Returns("pbkdf2-hashed-password");

        var request = new RegisterUserRequest(
            Email: "landlord@gmail.com",
            Password: "StrongPass123",
            FullName: "Landlord No Phone",
            Role: "Landlord",
            PhoneNumber: null,
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion);

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_TermsNotAccepted_ThrowsDomainValidationExceptionWithoutSaving()
    {
        var request = new RegisterUserRequest(
            Email: "student@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Nguyen Van Sinh Vien",
            Role: "Student",
            AcceptedTerms: false,
            TermsVersion: User.CurrentTermsVersion);

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("0.9")]
    [TestCase("2.0")]
    public async Task ExecuteAsync_UnsupportedTermsVersion_ThrowsDomainValidationExceptionWithoutSaving(string? version)
    {
        var request = new RegisterUserRequest(
            Email: "student@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Nguyen Van Sinh Vien",
            Role: "Student",
            AcceptedTerms: true,
            TermsVersion: version);

        await Assert.ThatAsync(
            async () => await _sut.ExecuteAsync(request),
            Throws.TypeOf<DomainValidationException>());

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_ReRegisterWithinCooldown_ThrowsVerificationCooldownException()
    {
        // UC-20 E5 / BR-AUTH-09: re-registering the same email within 60 s cooldown returns 429 VERIFICATION_COOLDOWN.
        var now = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        _clock.UtcNow.Returns(now);

        var recentPending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Nguyen Van Sinh Vien", "pbkdf2-hashed-password",
            UserRole.Student, null, "DTC225180", User.CurrentTermsVersion,
            now.AddSeconds(-20), "OLD_HASH", now.AddSeconds(-20));

        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);
        _pendingRepository.GetLatestByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(recentPending);

        var request = new RegisterUserRequest(
            Email: "student@ictu.edu.vn",
            Password: "StrongPass123",
            FullName: "Nguyen Van Sinh Vien",
            Role: "Student",
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion);

        var ex = Assert.ThrowsAsync<VerificationCooldownException>(async () => await _sut.ExecuteAsync(request));

        Assert.That(ex!.RetryAfterSeconds, Is.EqualTo(40));
        await _emailSender.DidNotReceiveWithAnyArgs().SendEmailVerificationOtpAsync(
            default!, default!, default!, default, default!, default);
        await _pendingRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}

