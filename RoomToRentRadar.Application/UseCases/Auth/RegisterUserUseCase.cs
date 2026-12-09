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

public sealed class RegisterUserUseCase : IRegisterUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly IPasswordHasherPort _passwordHasher;
    private readonly IEmailSenderPort _emailSender;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public RegisterUserUseCase(
        IUserRepository userRepository,
        IEmailVerificationRepository verificationRepository,
        IPasswordHasherPort passwordHasher,
        IEmailSenderPort emailSender,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _verificationRepository = verificationRepository ?? throw new ArgumentNullException(nameof(verificationRepository));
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
        User.ValidateTermsAcceptance(request.AcceptedTerms, request.TermsVersion);

        if (await _userRepository.ExistsByEmailAsync(email.Value, ct))
        {
            throw new DuplicateEmailException(email.Value);
        }

        var utcNow = _clock.UtcNow;
        var passwordHash = _passwordHasher.HashPassword(request.Password);

        var user = User.RegisterLocal(
            email: email.Value,
            passwordHash: passwordHash,
            fullName: request.FullName,
            role: role,
            phoneNumber: request.PhoneNumber,
            studentCode: request.StudentCode,
            utcNow: utcNow,
            acceptedTerms: request.AcceptedTerms,
            termsVersion: request.TermsVersion);

        // BR-AUTH-09 (T13.10): generate 6-digit OTP and send via real SMTP before persisting so delivery
        // failures never leave an orphaned user account blocking retry with 409 EMAIL_TAKEN.
        var plainOtp = EmailVerificationOtpGenerator.GenerateCode();
        var otpHash = EmailVerificationOtpGenerator.HashCode(plainOtp);
        var verificationCode = EmailVerificationCode.Create(user.Id, otpHash, utcNow);

        await _emailSender.SendEmailVerificationOtpAsync(
            user.Email.Value,
            user.FullName,
            plainOtp,
            EmailVerificationCode.DefaultExpiryMinutes,
            user.PreferredLanguage,
            ct);

        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            await _userRepository.AddAsync(user, innerCt);
            await _verificationRepository.AddAsync(verificationCode, innerCt);
        }, ct);

        _auditLogger.LogUserRegistered(
            user.Id,
            user.Email.Value,
            user.Role.ToString(),
            user.AuthProvider.ToString(),
            user.IsVerified);
        _auditLogger.LogEmailVerificationSent(user.Id, user.Email.Value, isResend: false);

        return new RegisterResultDto(
            Email: user.Email.Value,
            RequiresEmailVerification: true,
            ExpiresInSeconds: (int)EmailVerificationCode.DefaultExpiry.TotalSeconds,
            ResendCooldownSeconds: EmailVerificationCode.ResendCooldownSeconds);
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
