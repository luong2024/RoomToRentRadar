using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Auth;

public sealed class LoginUserUseCase : ILoginUserUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasherPort _passwordHasher;
    private readonly IJwtTokenServicePort _jwtTokenService;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IClock _clock;

    public LoginUserUseCase(
        IUserRepository userRepository,
        IPasswordHasherPort passwordHasher,
        IJwtTokenServicePort jwtTokenService,
        ISecurityAuditLoggerPort auditLogger,
        IClock clock)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _jwtTokenService = jwtTokenService;
        _auditLogger = auditLogger;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<AuthTokensDto> ExecuteAsync(LoginRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new DomainValidationException("Email and password are required.");
        }

        var email = EmailAddress.Create(request.Email);
        var utcNow = _clock.UtcNow;

        var user = await _userRepository.GetByEmailAsync(email.Value, ct);
        if (user == null)
        {
            _auditLogger.LogLoginFailed(email.Value, "AccountNotFound");
            throw new InvalidCredentialsException("Invalid email or password.");
        }

        user.EnsureNotLockedOut(utcNow);

        if (string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            _auditLogger.LogLoginFailed(email.Value, "SsoOnlyAccount");
            throw new InvalidCredentialsException("This account uses ICTU Student SSO. Please sign in with ICTU SSO.");
        }

        if (!_passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
        {
            user.RecordLoginFailure(utcNow);
            await _userRepository.UpdateAsync(user, ct);

            if (user.IsLockedOut(utcNow))
            {
                _auditLogger.LogAccountLockedOut(user.Id, user.Email.Value, user.LockoutEndUtc!.Value);
                throw new AccountLockedException(user.LockoutEndUtc!.Value);
            }

            _auditLogger.LogLoginFailed(email.Value, "PasswordMismatch");
            throw new InvalidCredentialsException("Invalid email or password.");
        }

        // BR-AUTH-09 (T13.10): only reveal unverified email status after password + lockout checks succeed.
        if (!user.IsEmailVerified)
        {
            _auditLogger.LogLoginFailed(email.Value, "EmailNotVerified");
            throw new EmailNotVerifiedException();
        }

        user.RecordLoginSuccess(utcNow);

        var tokens = AuthTokenSessionIssuer.Issue(user, _jwtTokenService, utcNow);

        await _userRepository.UpdateAsync(user, ct);
        _auditLogger.LogLoginSucceeded(user.Id, user.Email.Value, user.Role.ToString(), AuthProvider.Local.ToString());

        return tokens;
    }
}
