using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Auth;

// BR-AUTH-09 (T13.10 Rev 2): validates input, sends real SMTP OTP, and saves a temporary PendingEmailRegistration.
// No Users row or JWT is created until VerifyEmailUseCase confirms the 6-digit OTP.
public sealed class RegisterUserUseCase : IRegisterUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPendingEmailRegistrationRepository _pendingRepository;
    private readonly IPasswordHasherPort _passwordHasher;
    private readonly IEmailSenderPort _emailSender;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public RegisterUserUseCase(
        IUserRepository userRepository,
        IPendingEmailRegistrationRepository pendingRepository,
        IPasswordHasherPort passwordHasher,
        IEmailSenderPort emailSender,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _pendingRepository = pendingRepository ?? throw new ArgumentNullException(nameof(pendingRepository));
        _passwordHasher = passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
        _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RegisterResultDto> ExecuteAsync(RegisterUserRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = EmailAddress.Create(request.Email);
        var role = ParsePublicRole(request.Role);
        User.ValidatePlainPasswordComplexity(request.Password);
        // BR-AUTH-08 (T13.7): reject missing/false Terms acceptance or unsupported version before hitting persistence.
        var validatedTermsVersion = User.ValidateTermsAcceptance(request.AcceptedTerms, request.TermsVersion);

        if (await _userRepository.ExistsByEmailAsync(email.Value, ct))
        {
            throw new DuplicateEmailException(email.Value);
        }

        var utcNow = _clock.UtcNow;

        // Anti-spam SMTP: enforce 60-second cooldown per normalized email across pending registrations.
        var latestPending = await _pendingRepository.GetLatestByEmailAsync(email.Value, ct);
        if (latestPending is not null && !latestPending.IsCompleted)
        {
            var remainingSeconds = latestPending.GetRemainingCooldownSeconds(utcNow);
            if (remainingSeconds > 0)
            {
                throw new VerificationCooldownException(remainingSeconds);
            }
        }

        var passwordHash = _passwordHasher.HashPassword(request.Password);
        var plainOtp = EmailVerificationOtpGenerator.GenerateCode();
        var otpHash = EmailVerificationOtpGenerator.HashCode(plainOtp);

        var pending = PendingEmailRegistration.Create(
            email: email.Value,
            fullName: request.FullName,
            passwordHash: passwordHash,
            role: role,
            phoneNumber: request.PhoneNumber,
            studentCode: request.StudentCode,
            termsVersion: validatedTermsVersion,
            termsAcceptedAtUtc: utcNow,
            codeHash: otpHash,
            utcNow: utcNow,
            preferredLanguage: User.DefaultPreferredLanguage);

        // Send via real SMTP before persisting so delivery failure leaves no pending record or cooldown consumed.
        await _emailSender.SendEmailVerificationOtpAsync(
            pending.Email.Value,
            pending.FullName,
            plainOtp,
            PendingEmailRegistration.DefaultExpiryMinutes,
            pending.PreferredLanguage,
            ct);

        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            await _pendingRepository.RevokeActiveByEmailAsync(pending.Email.Value, utcNow, innerCt);
            await _pendingRepository.AddAsync(pending, innerCt);
        }, ct);

        _auditLogger.LogEmailVerificationSent(pending.Email.Value, isResend: false);

        return new RegisterResultDto(
            Email: pending.Email.Value,
            RequiresEmailVerification: true,
            ExpiresInSeconds: (int)PendingEmailRegistration.DefaultExpiry.TotalSeconds,
            ResendCooldownSeconds: PendingEmailRegistration.ResendCooldownSeconds);
    }

    private static UserRole ParsePublicRole(string rawRole)
    {
        if (string.IsNullOrWhiteSpace(rawRole))
        {
            throw new DomainValidationException("Role is required ('Student' or 'Landlord').");
        }

        if (!Enum.TryParse<UserRole>(rawRole.Trim(), ignoreCase: true, out var parsedRole) ||
            !Enum.IsDefined(typeof(UserRole), parsedRole))
        {
            throw new DomainValidationException($"Role '{rawRole}' is invalid. Supported public roles are 'Student' and 'Landlord'.");
        }

        if (parsedRole != UserRole.Student && parsedRole != UserRole.Landlord)
        {
            throw new ForbiddenRoleException("Public self-registration is only permitted for Student and Landlord roles.");
        }

        return parsedRole;
    }
}
