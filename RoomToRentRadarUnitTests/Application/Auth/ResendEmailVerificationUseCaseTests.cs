using NSubstitute;
using NUnit.Framework;
using RoomToRentRadar.Application.UseCases.Auth;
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
    private IPendingEmailRegistrationRepository _pendingRepository = null!;
    private IEmailSenderPort _emailSender = null!;
    private ISecurityAuditLoggerPort _auditLogger = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IClock _clock = null!;
    private ResendEmailVerificationUseCase _useCase = null!;

    [SetUp]
    public void SetUp()
    {
        _userRepository = Substitute.For<IUserRepository>();
        _pendingRepository = Substitute.For<IPendingEmailRegistrationRepository>();
        _emailSender = Substitute.For<IEmailSenderPort>();
        _auditLogger = Substitute.For<ISecurityAuditLoggerPort>();
        _unitOfWork = Substitute.For<IUnitOfWork>();
        _clock = Substitute.For<IClock>();

        _clock.UtcNow.Returns(Now);
        _unitOfWork.ExecuteAsync(Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => callInfo.Arg<Func<CancellationToken, Task>>()(callInfo.Arg<CancellationToken>()));

        _useCase = new ResendEmailVerificationUseCase(
            _userRepository,
            _pendingRepository,
            _emailSender,
            _auditLogger,
            _unitOfWork,
            _clock);
    }

    [Test]
    public async Task ExecuteAsync_AfterCooldown_SendsNewOtpAndRevokesPreviousPending()
    {
        var oldPending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student", "pw-hash", UserRole.Student, null, null, "1.0",
            Now.AddMinutes(-5), "OLDHASH", Now.AddSeconds(-70));

        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);
        _pendingRepository.GetLatestByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(oldPending);

        var result = await _useCase.ExecuteAsync(new ResendEmailVerificationRequest("student@ictu.edu.vn"));

        Assert.That(result.Email, Is.EqualTo("student@ictu.edu.vn"));
        Assert.That(result.ResendCooldownSeconds, Is.EqualTo(PendingEmailRegistration.ResendCooldownSeconds));
        await _emailSender.Received(1).SendEmailVerificationOtpAsync(
            "student@ictu.edu.vn", "Student", Arg.Is<string>(c => c.Length == 6),
            PendingEmailRegistration.DefaultExpiryMinutes, "en", Arg.Any<CancellationToken>());
        await _pendingRepository.Received(1).RevokeActiveByEmailAsync("student@ictu.edu.vn", Now, Arg.Any<CancellationToken>());
        await _pendingRepository.Received(1).AddAsync(Arg.Any<PendingEmailRegistration>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task ExecuteAsync_WithinCooldown_ThrowsVerificationCooldownException()
    {
        var recentPending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student", "pw-hash", UserRole.Student, null, null, "1.0",
            Now.AddMinutes(-5), "OLDHASH", Now.AddSeconds(-20));

        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);
        _pendingRepository.GetLatestByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(recentPending);

        var ex = Assert.ThrowsAsync<VerificationCooldownException>(async () =>
            await _useCase.ExecuteAsync(new ResendEmailVerificationRequest("student@ictu.edu.vn")));

        Assert.That(ex!.RetryAfterSeconds, Is.EqualTo(40));
        await _emailSender.DidNotReceiveWithAnyArgs().SendEmailVerificationOtpAsync(
            default!, default!, default!, default, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_UnknownEmail_ReturnsSuccessWithoutSendingMail()
    {
        _userRepository.ExistsByEmailAsync("ghost@example.com", Arg.Any<CancellationToken>()).Returns(false);
        _pendingRepository.GetLatestByEmailAsync("ghost@example.com", Arg.Any<CancellationToken>()).Returns((PendingEmailRegistration?)null);

        var result = await _useCase.ExecuteAsync(new ResendEmailVerificationRequest("ghost@example.com"));

        Assert.That(result.Email, Is.EqualTo("ghost@example.com"));
        await _emailSender.DidNotReceiveWithAnyArgs().SendEmailVerificationOtpAsync(
            default!, default!, default!, default, default!, default);
    }

    [Test]
    public async Task ExecuteAsync_SmtpFails_DoesNotRevokeOrSaveNewPending()
    {
        var oldPending = PendingEmailRegistration.Create(
            "student@ictu.edu.vn", "Student", "pw-hash", UserRole.Student, null, null, "1.0",
            Now.AddMinutes(-5), "OLDHASH", Now.AddSeconds(-70));
        _userRepository.ExistsByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(false);
        _pendingRepository.GetLatestByEmailAsync("student@ictu.edu.vn", Arg.Any<CancellationToken>()).Returns(oldPending);
        _emailSender.SendEmailVerificationOtpAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new EmailDeliveryException("SMTP down"));

        await Assert.ThatAsync(
            async () => await _useCase.ExecuteAsync(new ResendEmailVerificationRequest("student@ictu.edu.vn")),
            Throws.TypeOf<EmailDeliveryException>());

        await _pendingRepository.DidNotReceiveWithAnyArgs().RevokeActiveByEmailAsync(default!, default, default);
        await _pendingRepository.DidNotReceiveWithAnyArgs().AddAsync(default!, default);
    }
}
