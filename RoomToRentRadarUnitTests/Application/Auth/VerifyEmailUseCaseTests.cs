using System.Security.Cryptography;
using System.Text;
using NSubstitute;
using NUnit.Framework;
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
public sealed class VerifyEmailUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private IUserRepository _userRepository = null!;
    private IPendingEmailRegistrationRepository _pendingRepository = null!;
    private IJwtTokenServicePort _jwtTokenService = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private VerifyEmailUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _pendingRepository = Substitute.For<IPendingEmailRegistrationRepository>();
        _jwtTokenService = Substitute.For<IJwtTokenServicePort>();
        _auditLogger = Substitute.For<ISecurityAuditLoggerPort>();
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _unitOfWork.ExecuteAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => callInfo.Arg<Func<CancellationToken, Task>>()(callInfo.Arg<CancellationToken>()));

        _jwtTokenService.RefreshTokenLifetime.Returns(TimeSpan.FromDays(7));
        _jwtTokenService.GenerateRawRefreshToken().Returns("raw-refresh-token");
        _jwtTokenService.ComputeTokenHash("raw-refresh-token").Returns("hashed-refresh-token");
        _jwtTokenService.GenerateAccessToken(Arg.Any<User>(), Arg.Any<DateTime>())
            .Returns(new GeneratedAccessToken("access-jwt", "jti-1", Now.AddMinutes(30)));

        _useCase = new VerifyEmailUseCase(
            _userRepository,
            _pendingRepository,
            _jwtTokenService,
            _auditLogger,
            _unitOfWork,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_ValidOtp_CreatesUserMarksPendingCompletedAndReturnsTokens()
    {
        var pending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student Name", "pw-hash", UserRole.Student, null, "DTC1", "1.0",
            Now.AddMinutes(-2), Sha256Hex("123456"), Now.AddMinutes(-2));

        _pendingRepository.GetLatestActiveByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(pending);
        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);

        var tokens = await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "123456"));

        Assert.Multiple(() =>
        {
            Assert.That(tokens.AccessToken, Is.EqualTo("access-jwt"));
            Assert.That(tokens.RefreshToken, Is.EqualTo("raw-refresh-token"));
            Assert.That(tokens.User.Email, Is.EqualTo("student@ictu.edu.vn"));
            Assert.That(pending.IsCompleted, Is.True);
        });
        await _pendingRepository.Received(1).UpdateAsync(pending, Arg.Any<CancellationToken>());
        await _userRepository.Received(1).AddAsync(
            Arg.Is<User>(u => u.Email.Value == "student@ictu.edu.vn" && u.EmailVerifiedAtUtc == Now && u.Version == 1),
            Arg.Any<CancellationToken>());
        _auditLogger.Received(1).LogEmailVerified(Arg.Any<string>(), "student@ictu.edu.vn");
    }

    [Test]
    public async Task ExecuteAsync_NonSixDigitCode_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "12ab")),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_WrongOtp_IncrementsAttemptsAndDoesNotCreateUser()
    {
        var pending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student Name", "pw-hash", UserRole.Student, null, null, "1.0",
            Now.AddMinutes(-1), Sha256Hex("123456"), Now.AddMinutes(-1));

        _pendingRepository.GetLatestActiveByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(pending);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "999999")),
            Throws.TypeOf<InvalidVerificationCodeException>());

        Assert.That(pending.AttemptCount, Is.EqualTo(1));
        Assert.That(pending.IsRevoked, Is.False);
        await _pendingRepository.Received(1).UpdateAsync(pending, Arg.Any<CancellationToken>());
        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_FifthWrongOtp_RevokesPendingAndThrowsTooManyAttempts()
    {
        var pending = PendingEmailRegistration.Reconstitute(
            "p-1", "student@ictu.edu.vn", "Student Name", "pw-hash", UserRole.Student, null, null, "en", "1.0",
            Now.AddMinutes(-1), Sha256Hex("123456"), attemptCount: 4,
            createdAtUtc: Now.AddMinutes(-1), expiresAtUtc: Now.AddMinutes(9),
            completedAtUtc: null, revokedAtUtc: null, version: 1);

        _pendingRepository.GetLatestActiveByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(pending);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "000000")),
            Throws.TypeOf<VerificationTooManyAttemptsException>());

        Assert.That(pending.IsRevoked, Is.True);
        Assert.That(pending.AttemptCount, Is.EqualTo(5));
        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_ExpiredOtp_ThrowsVerificationCodeExpiredException()
    {
        var pending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student Name", "pw-hash", UserRole.Student, null, null, "1.0",
            Now.AddMinutes(-11), Sha256Hex("123456"), Now.AddMinutes(-11));

        _pendingRepository.GetLatestActiveByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(pending);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "123456")),
            Throws.TypeOf<VerificationCodeExpiredException>());
    }

    [Test]
    public async Task ExecuteAsync_NoActivePendingRegistration_ThrowsInvalidVerificationCodeException()
    {
        // UC-20a E1 / BR-AUTH-09: missing active pending registration returns 400 INVALID_VERIFICATION_CODE.
        _pendingRepository.GetLatestActiveByEmailAsync("ghost@ictu.edu.vn", Arg.Any<CancellationToken>())
            .Returns((PendingEmailRegistration?)null);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("ghost@ictu.edu.vn", "123456")),
            Throws.TypeOf<InvalidVerificationCodeException>());

        _auditLogger.Received(1).LogEmailVerificationFailed("ghost@ictu.edu.vn", "NoActivePendingRegistration");
        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    [Test]
    public async Task ExecuteAsync_EmailAlreadyExistsInUsers_ThrowsDuplicateEmailException()
    {
        // UC-20a E5 / BR-AUTH-09: concurrent registration of same email returns 409 EMAIL_TAKEN.
        var pending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student Name", "pw-hash", UserRole.Student, null, "DTC1", "1.0",
            Now.AddMinutes(-2), Sha256Hex("123456"), Now.AddMinutes(-2));

        _pendingRepository.GetLatestActiveByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(pending);
        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(true);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "123456")),
            Throws.TypeOf<DuplicateEmailException>());

        await _unitOfWork.DidNotReceiveWithAnyArgs().ExecuteAsync(default!, default);
        await _userRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }

    private static string Sha256Hex(string plain) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plain)));
}
