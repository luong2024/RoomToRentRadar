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
    private IEmailVerificationRepository _verificationRepository = null!;
    private IJwtTokenServicePort _jwtTokenService = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private VerifyEmailUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _verificationRepository = Substitute.For<IEmailVerificationRepository>();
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
            _verificationRepository,
            _jwtTokenService,
            _auditLogger,
            _unitOfWork,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_ValidOtp_MarksEmailVerifiedAndReturnsTokens()
    {
        var user = CreateUnverifiedStudent();
        var otpCode = EmailVerificationCode.Create(user.Id, Sha256Hex("123456"), Now.AddMinutes(-2));

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestActiveByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(otpCode);

        var tokens = await _useCase.ExecuteAsync(new VerifyEmailRequest(user.Email.Value, "123456"));

        Assert.That(tokens.AccessToken, Is.EqualTo("access-jwt"));
        Assert.That(tokens.RefreshToken, Is.EqualTo("raw-refresh-token"));
        Assert.That(tokens.User.IsEmailVerified, Is.True);
        Assert.That(user.IsEmailVerified, Is.True);
        Assert.That(otpCode.IsUsed, Is.True);
        await _verificationRepository.Received(1).UpdateAsync(otpCode, Arg.Any<CancellationToken>());
        await _userRepository.Received(1).UpdateAsync(user, Arg.Any<CancellationToken>());
        _auditLogger.Received(1).LogEmailVerified(user.Id, user.Email.Value);
    }

    [Test]
    public async Task ExecuteAsync_NonSixDigitCode_ThrowsDomainValidationException()
    {
        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest("student@ictu.edu.vn", "12ab")),
            Throws.TypeOf<DomainValidationException>());
    }

    [Test]
    public async Task ExecuteAsync_WrongOtp_IncrementsAttemptsAndThrowsInvalidVerificationCode()
    {
        var user = CreateUnverifiedStudent();
        var otpCode = EmailVerificationCode.Create(user.Id, Sha256Hex("123456"), Now.AddMinutes(-1));

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestActiveByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(otpCode);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest(user.Email.Value, "999999")),
            Throws.TypeOf<InvalidVerificationCodeException>());

        Assert.That(otpCode.AttemptCount, Is.EqualTo(1));
        Assert.That(otpCode.IsRevoked, Is.False);
        await _verificationRepository.Received(1).UpdateAsync(otpCode, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_FifthWrongOtp_RevokesCodeAndThrowsTooManyAttempts()
    {
        var user = CreateUnverifiedStudent();
        var otpCode = EmailVerificationCode.Reconstitute(
            "code-1", user.Id, Sha256Hex("123456"), attemptCount: 4,
            createdAtUtc: Now.AddMinutes(-1), expiresAtUtc: Now.AddMinutes(9),
            usedAtUtc: null, revokedAtUtc: null, version: 1);

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestActiveByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(otpCode);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest(user.Email.Value, "000000")),
            Throws.TypeOf<VerificationTooManyAttemptsException>());

        Assert.That(otpCode.IsRevoked, Is.True);
        Assert.That(otpCode.AttemptCount, Is.EqualTo(5));
    }

    [Test]
    public async Task ExecuteAsync_ExpiredOtp_ThrowsVerificationCodeExpiredException()
    {
        var user = CreateUnverifiedStudent();
        var otpCode = EmailVerificationCode.Create(user.Id, Sha256Hex("123456"), Now.AddMinutes(-11));

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestActiveByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(otpCode);

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new VerifyEmailRequest(user.Email.Value, "123456")),
            Throws.TypeOf<VerificationCodeExpiredException>());
    }

    private static User CreateUnverifiedStudent() =>
        User.RegisterLocal("student@ictu.edu.vn", "hash", "Student Name", UserRole.Student, null, "DTC1", Now.AddMinutes(-5));

    private static string Sha256Hex(string plain) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plain)));
}
