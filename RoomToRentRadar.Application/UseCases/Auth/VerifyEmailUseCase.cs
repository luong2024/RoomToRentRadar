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

// BR-AUTH-09 (T13.10): verifies a Local user's 6-digit email OTP and issues JWT + refresh tokens.
public sealed class VerifyEmailUseCase : IVerifyEmailUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IEmailVerificationRepository _verificationRepository;
    private readonly IJwtTokenServicePort _jwtTokenService;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public VerifyEmailUseCase(
        IUserRepository userRepository,
        IEmailVerificationRepository verificationRepository,
        IJwtTokenServicePort jwtTokenService,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _verificationRepository = verificationRepository ?? throw new ArgumentNullException(nameof(verificationRepository));
        _jwtTokenService = jwtTokenService ?? throw new ArgumentNullException(nameof(jwtTokenService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<AuthTokensDto> ExecuteAsync(VerifyEmailRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = EmailAddress.Create(request.Email);
        if (!EmailVerificationOtpGenerator.IsValidSixDigitCode(request.Code))
        {
            throw new DomainValidationException("Verification code must be a 6-digit number.");
        }

        var trimmedCode = request.Code.Trim();
        var utcNow = _clock.UtcNow;

        var user = await _userRepository.GetByEmailAsync(email.Value, ct);
        if (user is null || user.IsEmailVerified)
        {
            _auditLogger.LogEmailVerificationFailed(email.Value, "AccountNotFoundOrAlreadyVerified");
            throw new InvalidVerificationCodeException();
        }

        var verificationCode = await _verificationRepository.GetLatestActiveByUserIdAsync(user.Id, ct);
        if (verificationCode is null)
        {
            _auditLogger.LogEmailVerificationFailed(email.Value, "NoActiveCode");
            throw new InvalidVerificationCodeException();
        }

        if (verificationCode.IsExpired(utcNow))
        {
            _auditLogger.LogEmailVerificationFailed(email.Value, "CodeExpired");
            throw new VerificationCodeExpiredException();
        }

        if (!EmailVerificationOtpGenerator.VerifyHash(trimmedCode, verificationCode.CodeHash))
        {
            var revokedByLimit = verificationCode.RecordFailedAttempt(utcNow);
            await _verificationRepository.UpdateAsync(verificationCode, ct);

            if (revokedByLimit)
            {
                _auditLogger.LogEmailVerificationFailed(email.Value, "TooManyAttempts");
                throw new VerificationTooManyAttemptsException();
            }

            _auditLogger.LogEmailVerificationFailed(email.Value, "CodeMismatch");
            throw new InvalidVerificationCodeException();
        }

        AuthTokensDto tokens = null!;
        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            verificationCode.MarkUsed(utcNow);
            user.MarkEmailVerified(utcNow);
            tokens = AuthTokenSessionIssuer.Issue(user, _jwtTokenService, utcNow);

            await _verificationRepository.UpdateAsync(verificationCode, innerCt);
            await _userRepository.UpdateAsync(user, innerCt);
        }, ct);

        _auditLogger.LogEmailVerified(user.Id, user.Email.Value);
        return tokens;
    }
}
