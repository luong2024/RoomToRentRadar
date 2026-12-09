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

// BR-AUTH-09 (T13.10): resends a 6-digit email verification OTP enforcing a 60-second cooldown
// and anti-enumeration for unknown or already-verified addresses.
public sealed class ResendEmailVerificationUseCase : IResendEmailVerificationUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly IEmailSenderPort _emailSender;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ResendEmailVerificationUseCase(
        IUserRepository userRepository,
        IEmailVerificationRepository verificationRepository,
        IEmailSenderPort emailSender,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _verificationRepository = verificationRepository ?? throw new ArgumentNullException(nameof(verificationRepository));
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

        var user = await _userRepository.GetByEmailAsync(email.Value, ct);
        if (user is null || user.IsEmailVerified)
        {
            // Anti-enumeration: return identical success shape without disclosing account state.
            return new ResendVerificationResultDto(
                Email: email.Value,
                ExpiresInSeconds: (int)EmailVerificationCode.DefaultExpiry.TotalSeconds,
                ResendCooldownSeconds: EmailVerificationCode.ResendCooldownSeconds);
        }

        var latestCode = await _verificationRepository.GetLatestByUserIdAsync(user.Id, ct);
        if (latestCode is not null)
        {
            var remainingSeconds = latestCode.GetRemainingCooldownSeconds(utcNow);
            if (remainingSeconds > 0)
            {
                throw new VerificationCooldownException(remainingSeconds);
            }
        }

        var plainOtp = EmailVerificationOtpGenerator.GenerateCode();
        var otpHash = EmailVerificationOtpGenerator.HashCode(plainOtp);
        var newCode = EmailVerificationCode.Create(user.Id, otpHash, utcNow);

        // Send via real SMTP before persisting so a delivery failure never revokes the old code or consumes cooldown.
        await _emailSender.SendEmailVerificationOtpAsync(
            user.Email.Value,
            user.FullName,
            plainOtp,
            EmailVerificationCode.DefaultExpiryMinutes,
            user.PreferredLanguage,
            ct);

        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            await _verificationRepository.RevokeActiveByUserIdAsync(user.Id, utcNow, innerCt);
            await _verificationRepository.AddAsync(newCode, innerCt);
        }, ct);

        _auditLogger.LogEmailVerificationSent(user.Id, user.Email.Value, isResend: true);

        return new ResendVerificationResultDto(
            Email: user.Email.Value,
            ExpiresInSeconds: (int)EmailVerificationCode.DefaultExpiry.TotalSeconds,
            ResendCooldownSeconds: EmailVerificationCode.ResendCooldownSeconds);
    }
}
