using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Auth;

// BR-AUTH-09 (T13.10 Rev 2): resends a 6-digit OTP for a PendingEmailRegistration enforcing 60s cooldown
// and anti-enumeration for unknown or already-registered emails.
public sealed class ResendEmailVerificationUseCase : IResendEmailVerificationUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPendingEmailRegistrationRepository _pendingRepository;
    private readonly IEmailSenderPort _emailSender;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ResendEmailVerificationUseCase(
        IUserRepository userRepository,
        IPendingEmailRegistrationRepository pendingRepository,
        IEmailSenderPort emailSender,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _pendingRepository = pendingRepository ?? throw new ArgumentNullException(nameof(pendingRepository));
        _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<ResendVerificationResultDto> ExecuteAsync(
        ResendEmailVerificationRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = EmailAddress.Create(request.Email);
        var utcNow = _clock.UtcNow;

        if (await _userRepository.ExistsByEmailAsync(email.Value, ct))
        {
            return CreateSuccessResult(email.Value);
        }

        var latestPending = await _pendingRepository.GetLatestByEmailAsync(email.Value, ct);
        if (latestPending is null || latestPending.IsCompleted)
        {
            // Anti-enumeration: identical success response without sending email.
            return CreateSuccessResult(email.Value);
        }

        var remainingSeconds = latestPending.GetRemainingCooldownSeconds(utcNow);
        if (remainingSeconds > 0)
        {
            throw new VerificationCooldownException(remainingSeconds);
        }

        var plainOtp = EmailVerificationOtpGenerator.GenerateCode();
        var otpHash = EmailVerificationOtpGenerator.HashCode(plainOtp);
        var newPending = latestPending.CreateResendCopy(otpHash, utcNow);

        // Send via real SMTP before persisting so delivery failure never revokes the old code or consumes cooldown.
        await _emailSender.SendEmailVerificationOtpAsync(
            newPending.Email.Value,
            newPending.FullName,
            plainOtp,
            PendingEmailRegistration.DefaultExpiryMinutes,
            newPending.PreferredLanguage,
            ct);

        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            await _pendingRepository.RevokeActiveByEmailAsync(newPending.Email.Value, utcNow, innerCt);
            await _pendingRepository.AddAsync(newPending, innerCt);
        }, ct);

        _auditLogger.LogEmailVerificationSent(newPending.Email.Value, isResend: true);
        return CreateSuccessResult(newPending.Email.Value);
    }

    private static ResendVerificationResultDto CreateSuccessResult(string email) =>
        new(
            Email: email,
            ExpiresInSeconds: (int)PendingEmailRegistration.DefaultExpiry.TotalSeconds,
            ResendCooldownSeconds: PendingEmailRegistration.ResendCooldownSeconds);
}
