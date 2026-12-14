using RoomToRentRadar.Application.UseCases.Auth;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Application.Auth;

[TestFixture]
public class LoginWithGoogleUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc);

    private IUserRepository _userRepository = null!;
    private ISsoUserLookupRepository _ssoLookupRepository = null!;
    private IGoogleIdTokenVerifierPort _googleVerifier = null!;
    private IJwtTokenServicePort _jwtTokenService = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IClock _clock = null!;
    private LoginWithGoogleUseCase _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _ssoLookupRepository = Substitute.For<ISsoUserLookupRepository>();
        _googleVerifier = Substitute.For<IGoogleIdTokenVerifierPort>();
        _jwtTokenService = Substitute.For<IJwtTokenServicePort>();
        _auditLogger = Substitute.For<ISecurityAuditLoggerPort>();
        _clock = Substitute.For<IClock>();
        _clock.UtcNow.Returns(Now);

        _jwtTokenService.RefreshTokenLifetime.Returns(TimeSpan.FromDays(7));
        _jwtTokenService.GenerateRawRefreshToken().Returns("raw-refresh-token");
        _jwtTokenService.ComputeTokenHash("raw-refresh-token").Returns("hashed-refresh-token");
        _jwtTokenService.GenerateAccessToken(Arg.Any<User>(), Arg.Any<DateTime>())
            .Returns(ci => new GeneratedAccessToken("jwt-access-token", "jti-1", ci.Arg<DateTime>().AddMinutes(30)));

        _sut = new LoginWithGoogleUseCase(
            _userRepository,
            _ssoLookupRepository,
            _googleVerifier,
            _jwtTokenService,
            _auditLogger,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_Step1_NewPersonalGmailUser_ReturnsRequiresRegistrationWithoutPersisting()
    {
        // BR-AUTH-04, UC-22 A1
        _googleVerifier.VerifyIdTokenAsync("valid-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload(
                Email: "newuser@gmail.com",
                EmailVerified: true,
                FullName: "Nguyen Van A",
                SubjectId: "sub-new-1",
                HostedDomain: null,
                IsIctuHostedDomain: false,
                SuggestedStudentCode: null));

        var result = await _sut.ExecuteAsync(new GoogleLoginRequest("valid-token"));

        Assert.Multiple(() =>
        {
            Assert.That(result.RequiresRegistration, Is.True);
            Assert.That(result.Tokens, Is.Null);
            Assert.That(result.PendingRegistration, Is.Not.Null);
            Assert.That(result.PendingRegistration!.Email, Is.EqualTo("newuser@gmail.com"));
            Assert.That(result.PendingRegistration.FullName, Is.EqualTo("Nguyen Van A"));
            Assert.That(result.PendingRegistration.IsIctuEmail, Is.False);
            Assert.That(result.PendingRegistration.SuggestedStudentCode, Is.Null);
        });

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_Step1_NewIctuUser_ReturnsPendingRegistrationWithSuggestedStudentCode()
    {
        // BR-AUTH-04
        _googleVerifier.VerifyIdTokenAsync("ictu-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload(
                Email: "dtc235210045@ictu.edu.vn",
                EmailVerified: true,
                FullName: "Tran Thi B",
                SubjectId: "sub-ictu-1",
                HostedDomain: "ictu.edu.vn",
                IsIctuHostedDomain: true,
                SuggestedStudentCode: "DTC235210045"));

        var result = await _sut.ExecuteAsync(new GoogleLoginRequest("ictu-token"));

        Assert.Multiple(() =>
        {
            Assert.That(result.RequiresRegistration, Is.True);
            Assert.That(result.PendingRegistration!.IsIctuEmail, Is.True);
            Assert.That(result.PendingRegistration.SuggestedStudentCode, Is.EqualTo("DTC235210045"));
        });
    }

    [Test]
    public async Task ExecuteAsync_Step1_ExistingStudent_LinksAndSignsInImmediately()
    {
        var existing = User.RegisterLocal(
            email: "student@gmail.com",
            passwordHash: "hash",
            fullName: "Existing Student",
            role: UserRole.Student,
            phoneNumber: null,
            studentCode: null,
            utcNow: Now.AddDays(-2));

        _googleVerifier.VerifyIdTokenAsync("existing-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("student@gmail.com", true, "Existing Student", "sub-exist-1"));
        _userRepository.GetByEmailAsync("student@gmail.com", Arg.Any<CancellationToken>())
            .Returns(existing);

        var result = await _sut.ExecuteAsync(new GoogleLoginRequest("existing-token"));

        Assert.Multiple(() =>
        {
            Assert.That(result.RequiresRegistration, Is.False);
            Assert.That(result.Tokens, Is.Not.Null);
            Assert.That(result.Tokens!.AccessToken, Is.EqualTo("jwt-access-token"));
            Assert.That(result.Tokens.User.Email, Is.EqualTo("student@gmail.com"));
            Assert.That(existing.SsoSubjectId, Is.EqualTo("sub-exist-1"));
        });

        await _userRepository.Received(1).UpdateAsync(existing, Arg.Any<CancellationToken>());
        _auditLogger.Received(1).LogLoginSucceeded(existing.Id, existing.Email.Value, "Student", Arg.Any<string>());
    }

    [Test]
    public async Task ExecuteAsync_Step1_ExistingPendingLandlord_SignsInWithoutAutoVerifying()
    {
        // BR-AUTH-03, BR-AUTH-04
        var landlord = User.RegisterLocal(
            email: "landlord@gmail.com",
            passwordHash: "hash",
            fullName: "Pending Landlord",
            role: UserRole.Landlord,
            phoneNumber: "0912345678",
            studentCode: null,
            utcNow: Now.AddDays(-1));

        _googleVerifier.VerifyIdTokenAsync("ll-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("landlord@gmail.com", true, "Pending Landlord", "sub-ll-1"));
        _userRepository.GetByEmailAsync("landlord@gmail.com", Arg.Any<CancellationToken>())
            .Returns(landlord);

        var result = await _sut.ExecuteAsync(new GoogleLoginRequest("ll-token"));

        Assert.Multiple(() =>
        {
            Assert.That(result.RequiresRegistration, Is.False);
            Assert.That(result.Tokens!.User.Role, Is.EqualTo("Landlord"));
            Assert.That(result.Tokens.User.IsVerified, Is.False);
        });
    }

    [Test]
    public async Task ExecuteAsync_ExistingAdmin_BlocksLoginWithForbiddenRoleException()
    {
        // BR-AUTH-02, BR-AUTH-04: Admin strictly blocked from Google Sign-In.
        var admin = User.Reconstitute(
            id: "seed-admin",
            email: "admin@gmail.com",
            fullName: "Admin",
            passwordHash: "hash",
            role: UserRole.Admin,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: null,
            studentCode: null,
            isVerified: true,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: Now.AddDays(-5),
            updatedAtUtc: Now.AddDays(-5));

        _googleVerifier.VerifyIdTokenAsync("admin-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("admin@gmail.com", true, "Admin", "sub-admin-1"));
        _userRepository.GetByEmailAsync("admin@gmail.com", Arg.Any<CancellationToken>())
            .Returns(admin);

        Assert.ThrowsAsync<ForbiddenRoleException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest("admin-token")));

        await _userRepository.DidNotReceive().UpdateAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
        _auditLogger.Received(1).LogLoginFailed("admin@gmail.com", "AdminGoogleLoginBlocked");
    }

    [Test]
    public async Task ExecuteAsync_Step2_NewLandlordWithPhone_RegistersAndIssuesTokens()
    {
        _googleVerifier.VerifyIdTokenAsync("new-ll-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("hoa@gmail.com", true, "Co Hoa", "sub-hoa-1"));

        var result = await _sut.ExecuteAsync(new GoogleLoginRequest(
            IdToken: "new-ll-token",
            Role: "Landlord",
            FullName: "Nguyen Thi Hoa",
            PhoneNumber: "0912345678",
            AcceptedTerms: true,
            TermsVersion: User.CurrentTermsVersion));

        Assert.Multiple(() =>
        {
            Assert.That(result.RequiresRegistration, Is.False);
            Assert.That(result.Tokens, Is.Not.Null);
            Assert.That(result.Tokens!.User.Role, Is.EqualTo("Landlord"));
            Assert.That(result.Tokens.User.FullName, Is.EqualTo("Nguyen Thi Hoa"));
            Assert.That(result.Tokens.User.PhoneNumber, Is.EqualTo("0912345678"));
            Assert.That(result.Tokens.User.AuthProvider, Is.EqualTo("Google"));
            Assert.That(result.Tokens.User.IsVerified, Is.False);
            Assert.That(result.Tokens.User.TermsAcceptedAtUtc, Is.EqualTo(Now));
            Assert.That(result.Tokens.User.TermsVersion, Is.EqualTo(User.CurrentTermsVersion));
        });

        await _userRepository.Received(1).AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
        _auditLogger.Received(1).LogUserRegistered(Arg.Any<string>(), "hoa@gmail.com", "Landlord", "Google", false);
    }

    [Test]
    public async Task ExecuteAsync_Step2_TermsNotAccepted_ThrowsDomainValidationExceptionWithoutSaving()
    {
        _googleVerifier.VerifyIdTokenAsync("new-stu-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("stu@gmail.com", true, "Sinh Vien", "sub-stu-1"));

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest(
                IdToken: "new-stu-token",
                Role: "Student",
                AcceptedTerms: false,
                TermsVersion: User.CurrentTermsVersion)));

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_Step2_InvalidTermsVersion_ThrowsDomainValidationExceptionWithoutSaving()
    {
        _googleVerifier.VerifyIdTokenAsync("new-stu-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("stu@gmail.com", true, "Sinh Vien", "sub-stu-1"));

        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest(
                IdToken: "new-stu-token",
                Role: "Student",
                AcceptedTerms: true,
                TermsVersion: "9.9")));

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_Step2_AdminRoleRequested_ThrowsForbiddenRoleException()
    {
        _googleVerifier.VerifyIdTokenAsync("evil-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("attacker@gmail.com", true, "Attacker", "sub-atk-1"));

        Assert.ThrowsAsync<ForbiddenRoleException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest("evil-token", Role: "Admin")));

        await _userRepository.DidNotReceive().AddAsync(Arg.Any<User>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_UnverifiedGoogleEmail_ThrowsInvalidTokenException()
    {
        _googleVerifier.VerifyIdTokenAsync("unverified-token", Arg.Any<CancellationToken>())
            .Returns(new GoogleUserPayload("unverified@gmail.com", EmailVerified: false, "No Verify", "sub-u-1"));

        Assert.ThrowsAsync<InvalidTokenException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest("unverified-token")));
        await Task.CompletedTask;
    }

    [Test]
    public async Task ExecuteAsync_BlankIdToken_ThrowsDomainValidationException()
    {
        Assert.ThrowsAsync<DomainValidationException>(async () =>
            await _sut.ExecuteAsync(new GoogleLoginRequest("   ")));
        await Task.CompletedTask;
    }
}
