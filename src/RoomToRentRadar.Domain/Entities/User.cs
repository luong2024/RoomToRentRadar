using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Aggregate Root representing an authenticated platform user and their identity state.
/// Protects role invariants, active/inactive lifecycle, security stamp rotation, and external identity bindings.
/// </summary>
public sealed class User
{
    private readonly List<UserExternalLogin> _externalLogins = [];

    public Guid Id { get; private set; }

    public EmailAddress Email { get; private set; } = null!;

    public string? PasswordHash { get; private set; }

    public UserRole Role { get; private set; }

    public bool IsActive { get; private set; }

    public bool IsVerified { get; private set; }

    public string SecurityStamp { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    public string? AcceptedTermsVersion { get; private set; }

    public DateTimeOffset? TermsAcceptedAt { get; private set; }

    public string? AcceptedPrivacyVersion { get; private set; }

    public DateTimeOffset? PrivacyAcceptedAt { get; private set; }

    public DateTimeOffset? AgeConfirmedAt { get; private set; }

    public IReadOnlyCollection<UserExternalLogin> ExternalLogins => _externalLogins.AsReadOnly();

    private User()
    {
    }

    public static User RegisterLocalUser(
        EmailAddress email,
        string passwordHash,
        UserRole role,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(email);

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new InvalidUserStateException("Password hash is required for local user registration.");
        }

        UserRoleExtensions.EnsureSelfRegistrable(role);

        return new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = passwordHash,
            Role = role,
            IsActive = true,
            SecurityStamp = GenerateSecurityStamp(),
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    public static User RegisterGoogleUser(
        EmailAddress email,
        string providerSubject,
        UserRole role,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(email);

        if (string.IsNullOrWhiteSpace(providerSubject))
        {
            throw new InvalidUserStateException("Google subject identifier is required.");
        }

        UserRoleExtensions.EnsureSelfRegistrable(role);

        var userId = Guid.NewGuid();
        var user = new User
        {
            Id = userId,
            Email = email,
            PasswordHash = null,
            Role = role,
            IsActive = true,
            SecurityStamp = GenerateSecurityStamp(),
            CreatedAt = utcNow,
            UpdatedAt = utcNow,
            LastLoginAt = utcNow
        };

        user._externalLogins.Add(
            UserExternalLogin.Create(
                userId,
                UserExternalLogin.GoogleProvider,
                providerSubject,
                email,
                utcNow));

        return user;
    }

    /// <summary>
    /// Server-side administrative provisioning method. Never exposed to public registration endpoints.
    /// </summary>
    public static User ProvisionAdminUser(
        EmailAddress email,
        string passwordHash,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(email);

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new InvalidUserStateException("Password hash is required for administrator provisioning.");
        }

        return new User
        {
            Id = Guid.NewGuid(),
            Email = email,
            PasswordHash = passwordHash,
            Role = UserRole.Admin,
            IsActive = true,
            SecurityStamp = GenerateSecurityStamp(),
            CreatedAt = utcNow,
            UpdatedAt = utcNow
        };
    }

    public bool HasLocalPassword => !string.IsNullOrWhiteSpace(PasswordHash);

    public void MarkAsVerified(DateTimeOffset utcNow)
    {
        EnsureActive();
        IsVerified = true;
        UpdatedAt = utcNow;
    }

    public void EnsureActive()
    {
        if (!IsActive)
        {
            throw new UserInactiveException();
        }
    }

    public void RecordSuccessfulLogin(DateTimeOffset utcNow)
    {
        EnsureActive();
        LastLoginAt = utcNow;
        UpdatedAt = utcNow;
    }

    public void AcceptTerms(string termsVersion, DateTimeOffset acceptedAtUtc, DateTimeOffset? updatedAtUtc = null)
    {
        EnsureActive();
        AcceptedTermsVersion = TermsAcceptanceRecord.NormalizeAndValidateVersion(
            termsVersion,
            LegalDocumentType.TermsOfService);
        var normalizedAcceptedAt = acceptedAtUtc.ToUniversalTime();
        TermsAcceptedAt = normalizedAcceptedAt;
        var candidateUpdatedAt = (updatedAtUtc ?? normalizedAcceptedAt).ToUniversalTime();
        UpdatedAt = candidateUpdatedAt > UpdatedAt ? candidateUpdatedAt : UpdatedAt;
    }

    public void AcceptPrivacy(string privacyVersion, DateTimeOffset acceptedAtUtc, DateTimeOffset? updatedAtUtc = null)
    {
        EnsureActive();
        AcceptedPrivacyVersion = TermsAcceptanceRecord.NormalizeAndValidateVersion(
            privacyVersion,
            LegalDocumentType.PrivacyPolicy);
        var normalizedAcceptedAt = acceptedAtUtc.ToUniversalTime();
        PrivacyAcceptedAt = normalizedAcceptedAt;
        var candidateUpdatedAt = (updatedAtUtc ?? normalizedAcceptedAt).ToUniversalTime();
        UpdatedAt = candidateUpdatedAt > UpdatedAt ? candidateUpdatedAt : UpdatedAt;
    }

    public void ConfirmAge18Plus(DateTimeOffset utcNow)
    {
        EnsureActive();
        if (AgeConfirmedAt.HasValue)
        {
            return;
        }

        var normalizedNow = utcNow.ToUniversalTime();
        AgeConfirmedAt = normalizedNow;
        UpdatedAt = normalizedNow > UpdatedAt ? normalizedNow : UpdatedAt;
    }

    public bool HasAcceptedTermsVersion(string requiredVersion) =>
        !string.IsNullOrWhiteSpace(AcceptedTermsVersion) &&
        !string.IsNullOrWhiteSpace(requiredVersion) &&
        string.Equals(AcceptedTermsVersion.Trim(), requiredVersion.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool HasAcceptedPrivacyVersion(string requiredVersion) =>
        !string.IsNullOrWhiteSpace(AcceptedPrivacyVersion) &&
        !string.IsNullOrWhiteSpace(requiredVersion) &&
        string.Equals(AcceptedPrivacyVersion.Trim(), requiredVersion.Trim(), StringComparison.OrdinalIgnoreCase);

    public bool RequiresTermsAcceptance(string requiredTermsVersion) =>
        Role != UserRole.Admin && !HasAcceptedTermsVersion(requiredTermsVersion);

    public bool RequiresPrivacyAcceptance(string requiredPrivacyVersion) =>
        Role != UserRole.Admin && !HasAcceptedPrivacyVersion(requiredPrivacyVersion);

    public bool RequiresLegalAcceptance(string requiredTermsVersion, string requiredPrivacyVersion) =>
        Role != UserRole.Admin &&
        (!HasAcceptedTermsVersion(requiredTermsVersion) || !HasAcceptedPrivacyVersion(requiredPrivacyVersion));

    public void Deactivate(DateTimeOffset utcNow)
    {
        if (!IsActive)
        {
            return;
        }

        IsActive = false;
        SecurityStamp = GenerateSecurityStamp();
        UpdatedAt = utcNow;
    }

    public void Activate(DateTimeOffset utcNow)
    {
        if (IsActive)
        {
            return;
        }

        IsActive = true;
        SecurityStamp = GenerateSecurityStamp();
        UpdatedAt = utcNow;
    }

    public void ChangePassword(string newPasswordHash, DateTimeOffset utcNow)
    {
        EnsureActive();

        if (string.IsNullOrWhiteSpace(newPasswordHash))
        {
            throw new InvalidUserStateException("New password hash cannot be empty.");
        }

        PasswordHash = newPasswordHash;
        SecurityStamp = GenerateSecurityStamp();
        UpdatedAt = utcNow;
    }

    public void ChangeRole(UserRole newRole, UserRole actorRole, DateTimeOffset utcNow)
    {
        if (actorRole != UserRole.Admin)
        {
            throw new InvalidRoleException("Only an ADMIN actor is permitted to change a user's role.");
        }

        if (!Enum.IsDefined(newRole))
        {
            throw new InvalidRoleException($"Role '{newRole}' is not defined.");
        }

        if (Role == newRole)
        {
            return;
        }

        Role = newRole;
        SecurityStamp = GenerateSecurityStamp();
        UpdatedAt = utcNow;
    }

    public bool ValidateSecurityState(string? tokenSecurityStamp)
    {
        return IsActive &&
               !string.IsNullOrWhiteSpace(tokenSecurityStamp) &&
               string.Equals(SecurityStamp, tokenSecurityStamp, StringComparison.Ordinal);
    }

    public static User Reconstitute(
        Guid id,
        EmailAddress email,
        string? passwordHash,
        UserRole role,
        bool isActive,
        string securityStamp,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? lastLoginAt,
        IEnumerable<UserExternalLogin>? externalLogins = null,
        bool isVerified = false,
        string? acceptedTermsVersion = null,
        DateTimeOffset? termsAcceptedAt = null,
        string? acceptedPrivacyVersion = null,
        DateTimeOffset? privacyAcceptedAt = null,
        DateTimeOffset? ageConfirmedAt = null)
    {
        var user = new User
        {
            Id = id,
            Email = email,
            PasswordHash = passwordHash,
            Role = role,
            IsActive = isActive,
            SecurityStamp = securityStamp,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            LastLoginAt = lastLoginAt,
            IsVerified = isVerified,
            AcceptedTermsVersion = string.IsNullOrWhiteSpace(acceptedTermsVersion) ? null : acceptedTermsVersion.Trim(),
            TermsAcceptedAt = termsAcceptedAt?.ToUniversalTime(),
            AcceptedPrivacyVersion = string.IsNullOrWhiteSpace(acceptedPrivacyVersion) ? null : acceptedPrivacyVersion.Trim(),
            PrivacyAcceptedAt = privacyAcceptedAt?.ToUniversalTime(),
            AgeConfirmedAt = ageConfirmedAt?.ToUniversalTime()
        };

        if (externalLogins is not null)
        {
            user._externalLogins.AddRange(externalLogins);
        }

        return user;
    }

    private static string GenerateSecurityStamp() => Guid.NewGuid().ToString("N");
}
