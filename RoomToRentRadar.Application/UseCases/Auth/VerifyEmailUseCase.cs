using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Auth;

// BR-AUTH-09 (T13.10 Rev 2): verifies the 6-digit OTP on a PendingEmailRegistration,
// then atomically creates the real Users row (Version = 1) and issues JWT + refresh tokens.
public sealed class VerifyEmailUseCase : IVerifyEmailUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPendingEmailRegistrationRepository _pendingRepository;
    private readonly IJwtTokenServicePort _jwtTokenService;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public VerifyEmailUseCase(
        IUserRepository userRepository,
        IPendingEmailRegistrationRepository pendingRepository,
        IJwtTokenServicePort jwtTokenService,
        ISecurityAuditLoggerPort auditLogger,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _pendingRepository = pendingRepository ?? throw new ArgumentNullException(nameof(pendingRepository));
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

        var pending = await _pendingRepository.GetLatestActiveByEmailAsync(email.Value, ct);
        if (pending is null)
        {
            _auditLogger.LogEmailVerificationFailed(email.Value, "NoActivePendingRegistration");
            throw new InvalidVerificationCodeException();
        }

        if (pending.IsExpired(utcNow))
        {
            _auditLogger.LogEmailVerificationFailed(email.Value, "CodeExpired");
            throw new VerificationCodeExpiredException();
        }

        if (!EmailVerificationOtpGenerator.VerifyHash(trimmedCode, pending.CodeHash))
        {
            var revokedByLimit = pending.RecordFailedAttempt(utcNow);
            await _pendingRepository.UpdateAsync(pending, ct);

            if (revokedByLimit)
            {
                _auditLogger.LogEmailVerificationFailed(email.Value, "TooManyAttempts");
                throw new VerificationTooManyAttemptsException();
            }

            _auditLogger.LogEmailVerificationFailed(email.Value, "CodeMismatch");
            throw new InvalidVerificationCodeException();
        }

        if (await _userRepository.ExistsByEmailAsync(email.Value, ct))
        {
            throw new DuplicateEmailException(email.Value);
        }

        User createdUser = null!;
        AuthTokensDto tokens = null!;
        await _unitOfWork.ExecuteAsync(async innerCt =>
        {
            pending.MarkCompleted(utcNow);
            createdUser = pending.MaterializeUser(utcNow);
            tokens = AuthTokenSessionIssuer.Issue(createdUser, _jwtTokenService, utcNow);

            await _pendingRepository.UpdateAsync(pending, innerCt);
            await _userRepository.AddAsync(createdUser, innerCt);
        }, ct);

        _auditLogger.LogUserRegistered(
            createdUser.Id,
            createdUser.Email.Value,
            createdUser.Role.ToString(),
            createdUser.AuthProvider.ToString(),
            createdUser.IsVerified);
        _auditLogger.LogEmailVerified(createdUser.Id, createdUser.Email.Value);

        return tokens;
    }
}
