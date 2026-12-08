using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Inbound.UseCases.Auth;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Auth;

/// <summary>
/// All-user Google Sign-In use case (BR-AUTH-02, BR-AUTH-03, BR-AUTH-04, UC-22, T13.6).
/// Implements Option A 2-step flow for new users and blocks Admin accounts.
/// </summary>
public sealed class LoginWithGoogleUseCase : ILoginWithGoogleUseCase
{
    private readonly IUserRepository _userRepository;
    private readonly ISsoUserLookupRepository _ssoUserLookupRepository;
    private readonly IGoogleIdTokenVerifierPort _googleVerifier;
    private readonly IJwtTokenServicePort _jwtTokenService;
    private readonly ISecurityAuditLoggerPort _auditLogger;
    private readonly IClock _clock;

    public LoginWithGoogleUseCase(
        IUserRepository userRepository,
        ISsoUserLookupRepository ssoUserLookupRepository,
        IGoogleIdTokenVerifierPort googleVerifier,
        IJwtTokenServicePort jwtTokenService,
        ISecurityAuditLoggerPort auditLogger,
        IClock clock)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _ssoUserLookupRepository = ssoUserLookupRepository ?? throw new ArgumentNullException(nameof(ssoUserLookupRepository));
        _googleVerifier = googleVerifier ?? throw new ArgumentNullException(nameof(googleVerifier));
        _jwtTokenService = jwtTokenService ?? throw new ArgumentNullException(nameof(jwtTokenService));
        _auditLogger = auditLogger ?? throw new ArgumentNullException(nameof(auditLogger));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<GoogleLoginResultDto> ExecuteAsync(GoogleLoginRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.IdToken))
        {
            throw new DomainValidationException("Google ID token is required.");
        }

        var payload = await _googleVerifier.VerifyIdTokenAsync(request.IdToken, ct);
        if (!payload.EmailVerified)
        {
            _auditLogger.LogLoginFailed(payload.Email, "GoogleEmailNotVerified");
            throw new InvalidTokenException("Google account email must be verified.");
        }

        var email = EmailAddress.Create(payload.Email);
        var utcNow = _clock.UtcNow;

        var existingUser = await _ssoUserLookupRepository.GetBySsoSubjectIdAsync(payload.SubjectId, ct)
            ?? await _userRepository.GetByEmailAsync(email.Value, ct);

        if (existingUser is not null)
        {
            if (existingUser.Role == UserRole.Admin)
            {
                _auditLogger.LogLoginFailed(email.Value, "AdminGoogleLoginBlocked");
                throw new ForbiddenRoleException("Administrator accounts cannot sign in with Google.");
            }

            existingUser.EnsureNotLockedOut(utcNow);
            existingUser.LinkGoogleAccount(
                ssoSubjectId: payload.SubjectId,
                isIctuHostedDomain: payload.IsIctuHostedDomain,
                studentCode: payload.SuggestedStudentCode,
                utcNow: utcNow);
            existingUser.RecordLoginSuccess(utcNow);

            var existingTokens = AuthTokenSessionIssuer.Issue(existingUser, _jwtTokenService, utcNow);
            await _userRepository.UpdateAsync(existingUser, ct);

            _auditLogger.LogLoginSucceeded(
                existingUser.Id,
                existingUser.Email.Value,
                existingUser.Role.ToString(),
                existingUser.AuthProvider.ToString());

            return new GoogleLoginResultDto(
                RequiresRegistration: false,
                Tokens: existingTokens,
                PendingRegistration: null);
        }

        // Step 1: new Google user has not selected a role yet.
        if (string.IsNullOrWhiteSpace(request.Role))
        {
            return new GoogleLoginResultDto(
                RequiresRegistration: true,
                Tokens: null,
                PendingRegistration: new GooglePendingRegistrationDto(
                    Email: email.Value,
                    FullName: payload.FullName,
                    IsIctuEmail: payload.IsIctuHostedDomain,
                    SuggestedStudentCode: payload.SuggestedStudentCode));
        }

        // Step 2: complete sign-up for new Google user (Student or Landlord only).
        var role = ParsePublicRole(request.Role);
        var fullName = string.IsNullOrWhiteSpace(request.FullName)
            ? payload.FullName
            : request.FullName;
        var studentCode = !string.IsNullOrWhiteSpace(request.StudentCode)
            ? request.StudentCode
            : payload.SuggestedStudentCode;

        var newUser = User.RegisterGoogle(
            email: email.Value,
            fullName: fullName,
            ssoSubjectId: payload.SubjectId,
            role: role,
            phoneNumber: request.PhoneNumber,
            studentCode: studentCode,
            isIctuHostedDomain: payload.IsIctuHostedDomain,
            utcNow: utcNow,
            acceptedTerms: request.AcceptedTerms,
            termsVersion: request.TermsVersion);

        var newTokens = AuthTokenSessionIssuer.Issue(newUser, _jwtTokenService, utcNow);
        await _userRepository.AddAsync(newUser, ct);

        _auditLogger.LogUserRegistered(
            newUser.Id,
            newUser.Email.Value,
            newUser.Role.ToString(),
            newUser.AuthProvider.ToString(),
            newUser.IsVerified);
        _auditLogger.LogLoginSucceeded(
            newUser.Id,
            newUser.Email.Value,
            newUser.Role.ToString(),
            newUser.AuthProvider.ToString());

        return new GoogleLoginResultDto(
            RequiresRegistration: false,
            Tokens: newTokens,
            PendingRegistration: null)
        {
            IsNewlyRegistered = true
        };
    }

    private static UserRole ParsePublicRole(string rawRole)
    {
        if (!Enum.TryParse<UserRole>(rawRole.Trim(), ignoreCase: true, out var parsedRole) ||
            !Enum.IsDefined(typeof(UserRole), parsedRole))
        {
            throw new DomainValidationException($"Role '{rawRole}' is invalid. Supported public roles are 'Student' and 'Landlord'.");
        }

        if (parsedRole != UserRole.Student && parsedRole != UserRole.Landlord)
        {
            throw new ForbiddenRoleException("Google Sign-In registration is only permitted for Student and Landlord roles.");
        }

        return parsedRole;
    }
}
