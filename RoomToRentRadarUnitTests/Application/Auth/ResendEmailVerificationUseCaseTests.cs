using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.Application.UseCases.Auth;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadarUnitTests.Application.Auth;

[TestFixture]
public sealed class ResendEmailVerificationUseCaseTests
{
    private static readonly DateTime Now = new(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

    private IUserRepository _userRepository = null!;
    private IEmailVerificationRepository _verificationRepository = null!;
    private IEmailSenderPort _emailSender = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private ResendEmailVerificationUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _verificationRepository = Substitute.For<IEmailVerificationRepository>();
        _emailSender = Substitute.For<IEmailSenderPort>();
        _auditLogger = Substitute.For<ISecurityAuditLoggerPort>();
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _unitOfWork.ExecuteAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => callInfo.Arg<Func<CancellationToken, Task>>()(callInfo.Arg<CancellationToken>()));

        _useCase = new ResendEmailVerificationUseCase(
            _userRepository,
            _verificationRepository,
            _emailSender,
            _auditLogger,
            _unitOfWork,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_AfterCooldown_SendsNewOtpAndRevokesPrevious()
    {
        var user = User.RegisterLocal("student@ictu.edu.vn", "hash", "Student", UserRole.Student, null, null, Now.AddMinutes(-5));
        var oldCode = EmailVerificationCode.Create(user.Id, "OLDHASH", Now.AddSeconds(-70));

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(oldCode);

        var result = await _useCase.ExecuteAsync(new ResendEmailVerificationRequest(user.Email.Value));

        Assert.That(result.Email, Is.EqualTo(user.Email.Value));
        Assert.That(result.ResendCooldownSeconds, Is.EqualTo(EmailVerificationCode.ResendCooldownSeconds));
        await _emailSender.Received(1).SendEmailVerificationOtpAsync(
            user.Email.Value, user.FullName, Arg.Is<string>(c => c.Length == 6),
            EmailVerificationCode.DefaultExpiryMinutes, user.PreferredLanguage, Arg.Any<CancellationToken>());
        await _verificationRepository.Received(1).RevokeActiveByUserIdAsync(user.Id, Now, Arg.Any<CancellationToken>());
        await _verificationRepository.Received(1).AddAsync(Arg.Any<EmailVerificationCode>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_WithinCooldown_ThrowsVerificationCooldownException()
    {
        var user = User.RegisterLocal("student@ictu.edu.vn", "hash", "Student", UserRole.Student, null, null, Now.AddMinutes(-5));
        var recentCode = EmailVerificationCode.Create(user.Id, "OLDHASH", Now.AddSeconds(-20));

        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _verificationRepository.GetLatestByUserIdAsync(user.Id, Arg.Any<CancellationToken>()).Returns(recentCode);

        var ex = Assert.ThrowsAsync<VerificationCooldownException>(async () =>
            await _useCase.ExecuteAsync(new ResendEmailVerificationRequest(user.Email.Value)));

        Assert.That(ex!.RetryAfterSeconds, Is.EqualTo(40));
        await _emailSender.DidNotReceiveWithAnyArgs().SendEmailVerificationOtpAsync(
            default!, default!, default!, default, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UnknownEmail_ReturnsSuccessWithoutSendingMail()
    {
        _userRepository.GetByEmailAsync("ghost@example.com", Arg.Any<CancellationToken>()).Returns((User?)null);

        var result = await _useCase.ExecuteAsync(new ResendEmailVerificationRequest("ghost@example.com"));

        Assert.That(result.Email, Is.EqualTo("ghost@example.com"));
        await _emailSender.DidNotReceiveWithAnyArgs().SendEmailVerificationOtpAsync(
            default!, default!, default!, default, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_SmtpFails_DoesNotRevokeOrSaveNewCode()
    {
        var user = User.RegisterLocal("student@ictu.edu.vn", "hash", "Student", UserRole.Student, null, null, Now.AddMinutes(-5));
        _userRepository.GetByEmailAsync(user.Email.Value, Arg.Any<CancellationToken>()).Returns(user);
        _emailSender.SendEmailVerificationOtpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new EmailDeliveryException("SMTP down"));

        Assert.ThrowsAsync<EmailDeliveryException>(async () =>
            await _useCase.ExecuteAsync(new ResendEmailVerificationRequest(user.Email.Value)));

        await _verificationRepository.DidNotReceiveWithAnyArgs().RevokeActiveByUserIdAsync(default!, default, default);
        await _verificationRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
