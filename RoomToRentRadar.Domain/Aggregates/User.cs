using System.Globalization;
using System.Text.RegularExpressions;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Aggregates;

public sealed class User
{
    public const int MaxFailedLoginAttempts = 5;
    public static readonly TimeSpan DefaultLockoutDuration = TimeSpan.FromMinutes(15);
    public const int MaxStoredRefreshTokens = 10;
    public const int MaxFullNameLength = 100;
    // BR-ADM-01 / BR-ADM-02: maximum length for landlord rejection and admin lock reasons.
    public const int MaxAdminReasonLength = 500;

    // BR-CMP-02 / BR-I18N-02: defaults mirror migration 0002 (Users.SelectedCampusId / PreferredLanguage).
    public const string DefaultSelectedCampusId = "ICTU";
    public const string DefaultPreferredLanguage = "en";
    // BR-AUTH-08 (T13.7): current Terms of Service & Privacy Policy version required for public registration.
    public const string CurrentTermsVersion = "1.0";
    public static readonly IReadOnlyList<string> SupportedLanguages = new[] { "en", "vi" };

    private static readonly Regex VietnamPhoneRegex = new(
        @"^(0|\+84)[0-9]{9}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly List<RefreshTokenSession> _refreshTokens = new();

    public string Id { get; private set; }
    public EmailAddress Email { get; private set; }
    public string FullName { get; private set; }
    public string? PasswordHash { get; private set; }
    public UserRole Role { get; private set; }
    public AuthProvider AuthProvider { get; private set; }
    public string? SsoSubjectId { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? StudentCode { get; private set; }
    public bool IsVerified { get; private set; }
    // BR-AUTH-09 (T13.10): email OTP verification state, strictly separate from landlord IsVerified.
    public bool IsEmailVerified { get; private set; }
    public DateTime? EmailVerifiedAtUtc { get; private set; }
    // BR-ADM-01: explicit Landlord verification lifecycle (null for Student/Admin); kept in sync with IsVerified.
    public LandlordVerificationStatus? LandlordVerificationStatus { get; private set; }
    public string? LandlordRejectionReason { get; private set; }
    public int FailedLoginCount { get; private set; }
    public DateTime? LockoutEndUtc { get; private set; }
    // BR-ADM-02 / BR-ADM-03: manual Admin lock, separate from temporary failed-login LockoutEndUtc.
    public bool IsLockedByAdmin { get; private set; }
    public string? AdminLockReason { get; private set; }
    public DateTime? AdminLockedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }
    // BR-AUTH-08 (T13.7): server-recorded Terms & Privacy acceptance; null for legacy/seeded accounts.
    public DateTime? TermsAcceptedAtUtc { get; private set; }
    public string? TermsVersion { get; private set; }
    // BR-CMP-02: campus the user searches around; defaults to ICTU.
    public string SelectedCampusId { get; private set; }
    // BR-I18N-02: preferred UI language, restricted to SupportedLanguages.
    public string PreferredLanguage { get; private set; }
    // GUARDRAILS 1.5.2: optimistic concurrency version, starts at 1.
    public int Version { get; private set; }
    private string? _explicitConcurrencyToken;
    // ERD section 1: token = Version.ToString(); an explicit token only exists for the frozen CosmosDb adapter (ADR-002).
    public string ConcurrencyToken => _explicitConcurrencyToken ?? Version.ToString(CultureInfo.InvariantCulture);

    public IReadOnlyList<RefreshTokenSession> RefreshTokens => _refreshTokens.AsReadOnly();

    private User(
        string id,
        EmailAddress email,
        string fullName,
        string? passwordHash,
        UserRole role,
        AuthProvider authProvider,
        string? ssoSubjectId,
        string? phoneNumber,
        string? studentCode,
        bool isVerified,
        int failedLoginCount,
        DateTime? lockoutEndUtc,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        string selectedCampusId,
        string preferredLanguage,
        int version,
        IEnumerable<RefreshTokenSession>? refreshTokens = null,
        string? concurrencyToken = null,
        DateTime? termsAcceptedAtUtc = null,
        string? termsVersion = null,
        LandlordVerificationStatus? landlordVerificationStatus = null,
        string? landlordRejectionReason = null,
        bool isLockedByAdmin = false,
        string? adminLockReason = null,
        DateTime? adminLockedAtUtc = null,
        bool isEmailVerified = true,
        DateTime? emailVerifiedAtUtc = null)
    {
        // BR-CMP-02
        if (string.IsNullOrWhiteSpace(selectedCampusId))
        {
            throw new DomainValidationException("Selected campus is required.");
        }

        // BR-I18N-02: ordinal, case-sensitive match ('EN', 'Vi', 'fr' are rejected).
        if (preferredLanguage is null || !SupportedLanguages.Contains(preferredLanguage, StringComparer.Ordinal))
        {
            throw new DomainValidationException($"Preferred language '{preferredLanguage}' is not supported. Supported values: en, vi.");
        }

        // GUARDRAILS 1.5.2
        if (version < 1)
        {
            throw new DomainValidationException("Version must be greater than or equal to 1.");
        }

        // BR-ADM-01: derive or validate LandlordVerificationStatus in sync with IsVerified.
        LandlordVerificationStatus? resolvedVerificationStatus = null;
        string? resolvedRejectionReason = null;
        if (role == UserRole.Landlord)
        {
            resolvedVerificationStatus = landlordVerificationStatus
                ?? (isVerified ? Enums.LandlordVerificationStatus.Approved : Enums.LandlordVerificationStatus.Pending);

            if (!Enum.IsDefined(typeof(LandlordVerificationStatus), resolvedVerificationStatus.Value))
            {
                throw new DomainValidationException($"Landlord verification status '{resolvedVerificationStatus.Value}' is not recognized.");
            }

            if ((resolvedVerificationStatus == Enums.LandlordVerificationStatus.Approved) != isVerified)
            {
                throw new DomainValidationException("Landlord verification status must stay consistent with IsVerified.");
            }

            resolvedRejectionReason = NormalizeOptionalAdminReason(landlordRejectionReason, "Landlord rejection reason");
        }

        var resolvedAdminLockReason = isLockedByAdmin
            ? NormalizeOptionalAdminReason(adminLockReason, "Admin lock reason")
            : null;
        var resolvedAdminLockedAtUtc = isLockedByAdmin ? adminLockedAtUtc : null;

        Id = id;
        Email = email;
        FullName = fullName;
        PasswordHash = passwordHash;
        Role = role;
        AuthProvider = authProvider;
        SsoSubjectId = ssoSubjectId;
        PhoneNumber = phoneNumber;
        StudentCode = studentCode;
        IsVerified = isVerified;
        IsEmailVerified = isEmailVerified;
        EmailVerifiedAtUtc = isEmailVerified ? emailVerifiedAtUtc : null;
        LandlordVerificationStatus = resolvedVerificationStatus;
        LandlordRejectionReason = resolvedRejectionReason;
        FailedLoginCount = failedLoginCount;
        LockoutEndUtc = lockoutEndUtc;
        IsLockedByAdmin = isLockedByAdmin;
        AdminLockReason = resolvedAdminLockReason;
        AdminLockedAtUtc = resolvedAdminLockedAtUtc;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        TermsAcceptedAtUtc = termsAcceptedAtUtc;
        TermsVersion = string.IsNullOrWhiteSpace(termsVersion) ? null : termsVersion.Trim();
        SelectedCampusId = selectedCampusId;
        PreferredLanguage = preferredLanguage;
        Version = version;
        _explicitConcurrencyToken = string.IsNullOrWhiteSpace(concurrencyToken) ? null : concurrencyToken;

        if (refreshTokens != null)
        {
            _refreshTokens.AddRange(refreshTokens);
        }
    }

    public static User RegisterLocal(
        string email,
        string passwordHash,
        string fullName,
        UserRole role,
        string? phoneNumber,
        string? studentCode,
        DateTime utcNow,
        bool acceptedTerms = true,
        string? termsVersion = CurrentTermsVersion)
    {
        if (!Enum.IsDefined(typeof(UserRole), role))
        {
            throw new DomainValidationException($"Role '{(int)role}' is not a recognized role.");
        }

        if (role != UserRole.Student && role != UserRole.Landlord)
        {
            throw new ForbiddenRoleException("Public self-registration is only permitted for Student and Landlord roles.");
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new DomainValidationException("Full name is required.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainValidationException("Password hash is required.");
        }

        var validatedTermsVersion = ValidateTermsAcceptance(acceptedTerms, termsVersion);

        var emailAddress = EmailAddress.Create(email);
        var normalizedPhone = NormalizeAndValidatePhone(phoneNumber, required: role == UserRole.Landlord);
        var normalizedStudentCode = string.IsNullOrWhiteSpace(studentCode) ? null : studentCode.Trim().ToUpperInvariant();

        // Student is verified immediately; Landlord requires Admin approval before publishing rooms.
        var isVerified = role == UserRole.Student;

        return new User(
            id: Guid.NewGuid().ToString("N"),
            email: emailAddress,
            fullName: fullName.Trim(),
            passwordHash: passwordHash,
            role: role,
            authProvider: AuthProvider.Local,
            ssoSubjectId: null,
            phoneNumber: normalizedPhone,
            studentCode: normalizedStudentCode,
            isVerified: isVerified,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: utcNow,
            updatedAtUtc: utcNow,
            selectedCampusId: DefaultSelectedCampusId,
            preferredLanguage: DefaultPreferredLanguage,
            version: 1,
            termsAcceptedAtUtc: utcNow,
            termsVersion: validatedTermsVersion,
            isEmailVerified: false,
            emailVerifiedAtUtc: null);
    }

    // BR-AUTH-02, BR-AUTH-03, BR-AUTH-04, BR-AUTH-08 (T13.6, T13.7): Unified Google Sign-In registration for Student or Landlord (Admin strictly blocked).
    public static User RegisterGoogle(
        string email,
        string fullName,
        string ssoSubjectId,
        UserRole role,
        string? phoneNumber,
        string? studentCode,
        bool isIctuHostedDomain,
        DateTime utcNow,
        bool acceptedTerms = true,
        string? termsVersion = CurrentTermsVersion)
    {
        if (!Enum.IsDefined(typeof(UserRole), role))
        {
            throw new DomainValidationException($"Role '{(int)role}' is not a recognized role.");
        }

        if (role != UserRole.Student && role != UserRole.Landlord)
        {
            throw new ForbiddenRoleException("Google Sign-In registration is only permitted for Student and Landlord roles.");
        }

        var validatedFullName = ValidateProfileFullName(fullName);
        if (string.IsNullOrWhiteSpace(ssoSubjectId))
        {
            throw new DomainValidationException("Google subject identifier is required.");
        }

        var validatedTermsVersion = ValidateTermsAcceptance(acceptedTerms, termsVersion);

        var emailAddress = EmailAddress.Create(email);
        var normalizedPhone = NormalizeAndValidatePhone(phoneNumber, required: role == UserRole.Landlord);
        var isIctuStudent = role == UserRole.Student && isIctuHostedDomain && emailAddress.IsIctuStudentEmail();

        string? normalizedStudentCode = null;
        if (role == UserRole.Student)
        {
            normalizedStudentCode = !string.IsNullOrWhiteSpace(studentCode)
                ? studentCode.Trim().ToUpperInvariant()
                : isIctuStudent
                    ? emailAddress.Value.Split('@')[0].ToUpperInvariant()
                    : null;
        }

        // BR-AUTH-03: Student is verified immediately; Landlord requires Admin approval before publishing rooms.
        var isVerified = role == UserRole.Student;

        return new User(
            id: Guid.NewGuid().ToString("N"),
            email: emailAddress,
            fullName: validatedFullName,
            passwordHash: null,
            role: role,
            authProvider: AuthProvider.Google,
            ssoSubjectId: ssoSubjectId.Trim(),
            phoneNumber: normalizedPhone,
            studentCode: normalizedStudentCode,
            isVerified: isVerified,
            failedLoginCount: 0,
            lockoutEndUtc: null,
            createdAtUtc: utcNow,
            updatedAtUtc: utcNow,
            selectedCampusId: DefaultSelectedCampusId,
            preferredLanguage: DefaultPreferredLanguage,
            version: 1,
            termsAcceptedAtUtc: utcNow,
            termsVersion: validatedTermsVersion,
            isEmailVerified: true,
            emailVerifiedAtUtc: utcNow);
    }

    // BR-AUTH-08 (T13.7): public registration requires accepting the current Terms & Privacy version.
    public static string ValidateTermsAcceptance(bool acceptedTerms, string? termsVersion)
    {
        if (!acceptedTerms)
        {
            throw new DomainValidationException("You must accept the Terms of Service and Privacy Policy to register.");
        }

        var trimmed = termsVersion?.Trim();
        if (!string.Equals(trimmed, CurrentTermsVersion, StringComparison.Ordinal))
        {
            throw new DomainValidationException(
                $"Terms version '{termsVersion ?? string.Empty}' is not valid. Expected version '{CurrentTermsVersion}'.");
        }

        return CurrentTermsVersion;
    }

    public static User Reconstitute(
        string id,
        string email,
        string fullName,
        string? passwordHash,
        UserRole role,
        AuthProvider authProvider,
        string? ssoSubjectId,
        string? phoneNumber,
        string? studentCode,
        bool isVerified,
        int failedLoginCount,
        DateTime? lockoutEndUtc,
        DateTime createdAtUtc,
        DateTime updatedAtUtc,
        IEnumerable<RefreshTokenSession>? refreshTokens = null,
        string? concurrencyToken = null,
        string selectedCampusId = DefaultSelectedCampusId,
        string preferredLanguage = DefaultPreferredLanguage,
        int version = 1,
        DateTime? termsAcceptedAtUtc = null,
        string? termsVersion = null,
        LandlordVerificationStatus? landlordVerificationStatus = null,
        string? landlordRejectionReason = null,
        bool isLockedByAdmin = false,
        string? adminLockReason = null,
        DateTime? adminLockedAtUtc = null,
        bool isEmailVerified = true,
        DateTime? emailVerifiedAtUtc = null)
    {
        return new User(
            id,
            EmailAddress.Create(email),
            fullName,
            passwordHash,
            role,
            authProvider,
            ssoSubjectId,
            phoneNumber,
            studentCode,
            isVerified,
            failedLoginCount,
            lockoutEndUtc,
            createdAtUtc,
            updatedAtUtc,
            selectedCampusId: selectedCampusId,
            preferredLanguage: preferredLanguage,
            version: version,
            refreshTokens: refreshTokens,
            concurrencyToken: concurrencyToken,
            termsAcceptedAtUtc: termsAcceptedAtUtc,
            termsVersion: termsVersion,
            landlordVerificationStatus: landlordVerificationStatus,
            landlordRejectionReason: landlordRejectionReason,
            isLockedByAdmin: isLockedByAdmin,
            adminLockReason: adminLockReason,
            adminLockedAtUtc: adminLockedAtUtc,
            isEmailVerified: isEmailVerified,
            emailVerifiedAtUtc: emailVerifiedAtUtc);
    }

    // BR-AUTH-09 (T13.10): marks Local account email as verified after OTP validation.
    public void MarkEmailVerified(DateTime utcNow)
    {
        if (IsEmailVerified)
        {
            return;
        }

        IsEmailVerified = true;
        EmailVerifiedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    // Kept only for the frozen CosmosDb adapter (ADR-002) which stores an ETag; SQLite and in-memory adapters do not use it.
    public void SetConcurrencyToken(string? token)
    {
        _explicitConcurrencyToken = string.IsNullOrWhiteSpace(token) ? null : token;
    }

    // GUARDRAILS 1.5.2: repository calls this after a successful UPDATE that wrote Version = expected + 1; unlike Room.MarkPersisted the aggregate does not bump Version on mutation, the repository SQL does.
    public void MarkPersisted()
    {
        Version++;
        _explicitConcurrencyToken = null;
    }

    /// <summary>
    /// UC-24 / UC-25 self-service profile edit. Only provided (non-null) values are applied, and nothing
    /// changes unless every provided value is valid. Role, verification and e-mail are never touched
    /// (GUARDRAILS 1.5.1). Returns <c>false</c> when no value actually differs.
    /// </summary>
    public bool UpdateProfile(
        string? fullName,
        string? phoneNumber,
        string? selectedCampusId,
        string? preferredLanguage,
        DateTime utcNow)
    {
        var newFullName = fullName is null ? FullName : ValidateProfileFullName(fullName);

        var newPhoneNumber = PhoneNumber;
        if (phoneNumber is not null)
        {
            // A blank value is rejected rather than treated as "clear": Landlords must keep a phone number.
            newPhoneNumber = NormalizeAndValidatePhone(phoneNumber, required: false)
                ?? throw new DomainValidationException("Phone number cannot be blank.");
        }

        var newCampusId = SelectedCampusId;
        if (selectedCampusId is not null)
        {
            // BR-CMP-02: whether the campus exists is checked by the use case.
            if (string.IsNullOrWhiteSpace(selectedCampusId))
            {
                throw new DomainValidationException("Selected campus is required.");
            }

            newCampusId = selectedCampusId.Trim();
        }

        // BR-I18N-02
        if (preferredLanguage is not null && !SupportedLanguages.Contains(preferredLanguage, StringComparer.Ordinal))
        {
            throw new DomainValidationException($"Preferred language '{preferredLanguage}' is not supported. Supported values: en, vi.");
        }

        var newLanguage = preferredLanguage ?? PreferredLanguage;

        if (string.Equals(newFullName, FullName, StringComparison.Ordinal) &&
            string.Equals(newPhoneNumber, PhoneNumber, StringComparison.Ordinal) &&
            string.Equals(newCampusId, SelectedCampusId, StringComparison.Ordinal) &&
            string.Equals(newLanguage, PreferredLanguage, StringComparison.Ordinal))
        {
            return false;
        }

        FullName = newFullName;
        PhoneNumber = newPhoneNumber;
        SelectedCampusId = newCampusId;
        PreferredLanguage = newLanguage;
        UpdatedAtUtc = utcNow;
        return true;
    }

    public bool IsLockedOut(DateTime utcNow) =>
        IsLockedByAdmin || (LockoutEndUtc.HasValue && LockoutEndUtc.Value > utcNow);

    public void EnsureNotLockedOut(DateTime utcNow)
    {
        if (IsLockedByAdmin)
        {
            throw new AccountLockedException(AdminLockReason);
        }

        if (LockoutEndUtc.HasValue && LockoutEndUtc.Value > utcNow)
        {
            throw new AccountLockedException(LockoutEndUtc.Value);
        }
    }

    public void RecordLoginSuccess(DateTime utcNow)
    {
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        UpdatedAtUtc = utcNow;
    }

    public void RecordLoginFailure(DateTime utcNow)
    {
        if (LockoutEndUtc.HasValue && LockoutEndUtc.Value <= utcNow)
        {
            FailedLoginCount = 0;
            LockoutEndUtc = null;
        }

        FailedLoginCount++;
        if (FailedLoginCount >= MaxFailedLoginAttempts)
        {
            LockoutEndUtc = utcNow.Add(DefaultLockoutDuration);
        }

        UpdatedAtUtc = utcNow;
    }

    // BR-AUTH-02, BR-AUTH-03, BR-AUTH-04 (T13.6): Link Google account to an existing Student or Landlord (Admin strictly blocked).
    public void LinkGoogleAccount(
        string ssoSubjectId,
        bool isIctuHostedDomain,
        string? studentCode,
        DateTime utcNow)
    {
        if (Role == UserRole.Admin)
        {
            throw new ForbiddenRoleException("Administrator accounts cannot sign in with Google.");
        }

        if (string.IsNullOrWhiteSpace(ssoSubjectId))
        {
            throw new DomainValidationException("Google subject identifier is required.");
        }

        var trimmedSubject = ssoSubjectId.Trim();
        if (!string.IsNullOrWhiteSpace(SsoSubjectId) &&
            !string.Equals(SsoSubjectId, trimmedSubject, StringComparison.Ordinal))
        {
            throw new InvalidTokenException("This account is already linked to a different Google identity.");
        }

        SsoSubjectId = trimmedSubject;

        if (Role == UserRole.Student && isIctuHostedDomain && Email.IsIctuStudentEmail())
        {
            if (string.IsNullOrWhiteSpace(StudentCode) && !string.IsNullOrWhiteSpace(studentCode))
            {
                StudentCode = studentCode.Trim().ToUpperInvariant();
            }

            IsVerified = true;
        }

        // BR-AUTH-03: Never auto-verify an existing Landlord when linking Google.
        UpdatedAtUtc = utcNow;
    }

    // BR-AUTH-03, BR-ADM-01: Approve a Pending Landlord registration.
    public void ApproveLandlord(DateTime utcNow)
    {
        if (Role != UserRole.Landlord)
        {
            throw new DomainValidationException("Only accounts with the Landlord role require Landlord approval.");
        }

        if (LandlordVerificationStatus != Enums.LandlordVerificationStatus.Pending)
        {
            throw new InvalidStateTransitionException(
                $"Landlord '{Id}' cannot be approved from status '{LandlordVerificationStatus}'.");
        }

        LandlordVerificationStatus = Enums.LandlordVerificationStatus.Approved;
        LandlordRejectionReason = null;
        IsVerified = true;
        UpdatedAtUtc = utcNow;
    }

    // BR-ADM-01: Reject a Pending Landlord registration with a required reason (1-500 chars).
    public void RejectLandlord(string reason, DateTime utcNow)
    {
        if (Role != UserRole.Landlord)
        {
            throw new DomainValidationException("Only accounts with the Landlord role can be rejected as a Landlord.");
        }

        if (LandlordVerificationStatus != Enums.LandlordVerificationStatus.Pending)
        {
            throw new InvalidStateTransitionException(
                $"Landlord '{Id}' cannot be rejected from status '{LandlordVerificationStatus}'.");
        }

        var validatedReason = ValidateRequiredAdminReason(reason, "Rejection reason");
        LandlordVerificationStatus = Enums.LandlordVerificationStatus.Rejected;
        LandlordRejectionReason = validatedReason;
        IsVerified = false;
        UpdatedAtUtc = utcNow;
    }

    // BR-ADM-02: Manually lock a non-Admin account with a required reason and revoke all active refresh tokens.
    public void LockByAdmin(string adminUserId, string reason, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(adminUserId))
        {
            throw new DomainValidationException("Admin user ID is required.");
        }

        if (string.Equals(Id, adminUserId.Trim(), StringComparison.Ordinal))
        {
            throw new ForbiddenRoleException("Administrators cannot lock their own account.");
        }

        if (Role == UserRole.Admin)
        {
            throw new ForbiddenRoleException("Administrator accounts cannot be locked.");
        }

        if (IsLockedByAdmin)
        {
            throw new InvalidStateTransitionException($"Account '{Id}' is already locked by an administrator.");
        }

        var validatedReason = ValidateRequiredAdminReason(reason, "Lock reason");
        IsLockedByAdmin = true;
        AdminLockReason = validatedReason;
        AdminLockedAtUtc = utcNow;
        RevokeAllRefreshTokens(utcNow);
    }

    // BR-ADM-03: Unlock an admin-locked or temporarily auto-locked account and reset failed login counters.
    public void UnlockByAdmin(DateTime utcNow)
    {
        if (!IsLockedOut(utcNow))
        {
            throw new InvalidStateTransitionException($"Account '{Id}' is not currently locked.");
        }

        IsLockedByAdmin = false;
        AdminLockReason = null;
        AdminLockedAtUtc = null;
        FailedLoginCount = 0;
        LockoutEndUtc = null;
        UpdatedAtUtc = utcNow;
    }

    public void EnsureCanPublishListing()
    {
        if (Role != UserRole.Landlord && Role != UserRole.Admin)
        {
            throw new ForbiddenRoleException("Only Landlord or Admin accounts are permitted to publish room listings.");
        }

        if (Role == UserRole.Landlord && !IsVerified)
        {
            throw new LandlordNotApprovedException(Id);
        }
    }

    public RefreshTokenSession IssueRefreshToken(
        string tokenHash,
        string jwtId,
        DateTime utcNow,
        TimeSpan lifetime)
    {
        if (string.IsNullOrWhiteSpace(tokenHash))
        {
            throw new DomainValidationException("Refresh token hash is required.");
        }

        if (string.IsNullOrWhiteSpace(jwtId))
        {
            throw new DomainValidationException("JWT ID is required.");
        }

        var session = new RefreshTokenSession(
            tokenHash: tokenHash,
            jwtId: jwtId,
            createdAtUtc: utcNow,
            expiresAtUtc: utcNow.Add(lifetime));

        _refreshTokens.Add(session);
        TrimRefreshTokenHistory();
        UpdatedAtUtc = utcNow;
        return session;
    }

    public RefreshTokenSession RotateRefreshToken(
        string currentTokenHash,
        string newTokenHash,
        string newJwtId,
        DateTime utcNow,
        TimeSpan lifetime)
    {
        var existing = _refreshTokens.FirstOrDefault(t => t.TokenHash == currentTokenHash);
        if (existing == null)
        {
            throw new InvalidTokenException("Refresh token does not exist.");
        }

        if (existing.IsRevoked)
        {
            RevokeAllRefreshTokens(utcNow);
            throw new InvalidTokenException("Refresh token has already been revoked.");
        }

        if (existing.IsExpired(utcNow))
        {
            existing.Revoke(utcNow);
            throw new InvalidTokenException("Refresh token has expired.");
        }

        existing.Revoke(utcNow, replacedByTokenHash: newTokenHash);
        return IssueRefreshToken(newTokenHash, newJwtId, utcNow, lifetime);
    }

    public void RevokeRefreshToken(string tokenHash, DateTime utcNow)
    {
        var existing = _refreshTokens.FirstOrDefault(t => t.TokenHash == tokenHash);
        if (existing == null || !existing.IsActive(utcNow))
        {
            throw new InvalidTokenException("Refresh token is invalid or already inactive.");
        }

        existing.Revoke(utcNow);
        UpdatedAtUtc = utcNow;
    }

    public void RevokeAllRefreshTokens(DateTime utcNow)
    {
        foreach (var token in _refreshTokens.Where(t => !t.IsRevoked))
        {
            token.Revoke(utcNow);
        }

        UpdatedAtUtc = utcNow;
    }

    public static void ValidatePlainPasswordComplexity(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8 || password.Length > 128)
        {
            throw new DomainValidationException("Password must be between 8 and 128 characters long.");
        }

        var hasUpper = password.Any(char.IsUpper);
        var hasLower = password.Any(char.IsLower);
        var hasDigit = password.Any(char.IsDigit);

        if (!hasUpper || !hasLower || !hasDigit)
        {
            throw new DomainValidationException("Password must contain at least one uppercase letter, one lowercase letter, and one digit.");
        }
    }

    public static string? NormalizeAndValidatePhone(string? phoneNumber, bool required)
    {
        if (string.IsNullOrWhiteSpace(phoneNumber))
        {
            if (required)
            {
                throw new DomainValidationException("A valid phone number is required for Landlord registration.");
            }

            return null;
        }

        var normalized = phoneNumber.Trim().Replace(" ", string.Empty).Replace("-", string.Empty);
        if (!VietnamPhoneRegex.IsMatch(normalized))
        {
            throw new DomainValidationException($"'{phoneNumber}' is not a valid phone number.");
        }

        return normalized;
    }

    private static string ValidateProfileFullName(string fullName)
    {
        var trimmed = fullName.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaxFullNameLength)
        {
            throw new DomainValidationException($"Full name must be between 1 and {MaxFullNameLength} characters long.");
        }

        return trimmed;
    }

    private static string ValidateRequiredAdminReason(string reason, string fieldName)
    {
        var trimmed = reason?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > MaxAdminReasonLength)
        {
            throw new DomainValidationException($"{fieldName} must be between 1 and {MaxAdminReasonLength} characters long.");
        }

        return trimmed;
    }

    private static string? NormalizeOptionalAdminReason(string? reason, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        var trimmed = reason.Trim();
        if (trimmed.Length > MaxAdminReasonLength)
        {
            throw new DomainValidationException($"{fieldName} must not exceed {MaxAdminReasonLength} characters.");
        }

        return trimmed;
    }

    private void TrimRefreshTokenHistory()
    {
        while (_refreshTokens.Count > MaxStoredRefreshTokens)
        {
            var oldest = _refreshTokens
                .OrderBy(t => t.IsActive(DateTime.UtcNow) ? 1 : 0)
                .ThenBy(t => t.CreatedAtUtc)
                .First();
            _refreshTokens.Remove(oldest);
        }
    }
}
