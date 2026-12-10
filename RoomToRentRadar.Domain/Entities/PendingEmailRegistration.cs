using System.Globalization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// BR-AUTH-09 (T13.10 Rev 2): temporary pending Local registration holding hashed password + SHA-256 OTP hash.
/// No Users row is created until OTP verification succeeds.
/// </summary>
public sealed class PendingEmailRegistration
{
    public const int CodeLength = 6;
    public const int DefaultExpiryMinutes = 10;
    public const int MaxFailedAttempts = 5;
    public const int ResendCooldownSeconds = 60;

    public static readonly TimeSpan DefaultExpiry = TimeSpan.FromMinutes(DefaultExpiryMinutes);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(ResendCooldownSeconds);

    public string Id { get; private set; }
    public EmailAddress Email { get; private set; }
    public string FullName { get; private set; }
    public string PasswordHash { get; private set; }
    public UserRole Role { get; private set; }
    public string? PhoneNumber { get; private set; }
    public string? StudentCode { get; private set; }
    public string PreferredLanguage { get; private set; }
    public string TermsVersion { get; private set; }
    public DateTime TermsAcceptedAtUtc { get; private set; }
    public string CodeHash { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public int Version { get; private set; }
    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    public bool IsCompleted => CompletedAtUtc.HasValue;
    public bool IsRevoked => RevokedAtUtc.HasValue;

    private PendingEmailRegistration(
        string id,
        EmailAddress email,
        string fullName,
        string passwordHash,
        UserRole role,
        string? phoneNumber,
        string? studentCode,
        string preferredLanguage,
        string termsVersion,
        DateTime termsAcceptedAtUtc,
        string codeHash,
        int attemptCount,
        DateTime createdAtUtc,
        DateTime expiresAtUtc,
        DateTime? completedAtUtc,
        DateTime? revokedAtUtc,
        int version)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Pending registration id is required.");
        }

        if (string.IsNullOrWhiteSpace(fullName) || fullName.Trim().Length > User.MaxFullNameLength)
        {
            throw new DomainValidationException($"Full name must be between 1 and {User.MaxFullNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new DomainValidationException("Password hash is required.");
        }

        if (role != UserRole.Student && role != UserRole.Landlord)
        {
            throw new ForbiddenRoleException("Public self-registration is only permitted for Student and Landlord roles.");
        }

        if (string.IsNullOrWhiteSpace(preferredLanguage) || !User.SupportedLanguages.Contains(preferredLanguage, StringComparer.Ordinal))
        {
            throw new DomainValidationException($"Preferred language '{preferredLanguage}' is not supported.");
        }

        if (string.IsNullOrWhiteSpace(termsVersion))
        {
            throw new DomainValidationException("Terms version is required.");
        }

        if (string.IsNullOrWhiteSpace(codeHash))
        {
            throw new DomainValidationException("Verification code hash is required.");
        }

        if (attemptCount < 0)
        {
            throw new DomainValidationException("Attempt count cannot be negative.");
        }

        if (expiresAtUtc <= createdAtUtc)
        {
            throw new DomainValidationException("Verification code expiry must be after creation time.");
        }

        if (version < 1)
        {
            throw new DomainValidationException("Version must be greater than or equal to 1.");
        }

        Id = id.Trim();
        Email = email;
        FullName = fullName.Trim();
        PasswordHash = passwordHash;
        Role = role;
        PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
        StudentCode = string.IsNullOrWhiteSpace(studentCode) ? null : studentCode.Trim().ToUpperInvariant();
        PreferredLanguage = preferredLanguage;
        TermsVersion = termsVersion.Trim();
        TermsAcceptedAtUtc = termsAcceptedAtUtc;
        CodeHash = codeHash.Trim();
        AttemptCount = attemptCount;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        CompletedAtUtc = completedAtUtc;
        RevokedAtUtc = revokedAtUtc;
        Version = version;
    }

    public static PendingEmailRegistration Create(
        string email,
        string fullName,
        string passwordHash,
        UserRole role,
        string? phoneNumber,
        string? studentCode,
        string termsVersion,
        DateTime termsAcceptedAtUtc,
        string codeHash,
        DateTime utcNow,
        string preferredLanguage = User.DefaultPreferredLanguage)
    {
        // Validate all User.RegisterLocal invariants up front so a pending registration can never fail on verify.
        var preview = User.RegisterLocal(
            email: email,
            passwordHash: passwordHash,
            fullName: fullName,
            role: role,
            phoneNumber: phoneNumber,
            studentCode: studentCode,
            utcNow: utcNow,
            acceptedTerms: true,
            termsVersion: termsVersion,
            termsAcceptedAtUtc: termsAcceptedAtUtc);

        return new PendingEmailRegistration(
            id: Guid.NewGuid().ToString("N"),
            email: preview.Email,
            fullName: preview.FullName,
            passwordHash: passwordHash,
            role: preview.Role,
            phoneNumber: preview.PhoneNumber,
            studentCode: preview.StudentCode,
            preferredLanguage: preferredLanguage,
            termsVersion: preview.TermsVersion ?? User.CurrentTermsVersion,
            termsAcceptedAtUtc: termsAcceptedAtUtc,
            codeHash: codeHash,
            attemptCount: 0,
            createdAtUtc: utcNow,
            expiresAtUtc: utcNow.Add(DefaultExpiry),
            completedAtUtc: null,
            revokedAtUtc: null,
            version: 1);
    }

    public static PendingEmailRegistration Reconstitute(
        string id,
        string email,
        string fullName,
        string passwordHash,
        UserRole role,
        string? phoneNumber,
        string? studentCode,
        string preferredLanguage,
        string termsVersion,
        DateTime termsAcceptedAtUtc,
        string codeHash,
        int attemptCount,
        DateTime createdAtUtc,
        DateTime expiresAtUtc,
        DateTime? completedAtUtc,
        DateTime? revokedAtUtc,
        int version)
    {
        return new PendingEmailRegistration(
            id: id,
            email: EmailAddress.Create(email),
            fullName: fullName,
            passwordHash: passwordHash,
            role: role,
            phoneNumber: phoneNumber,
            studentCode: studentCode,
            preferredLanguage: preferredLanguage,
            termsVersion: termsVersion,
            termsAcceptedAtUtc: termsAcceptedAtUtc,
            codeHash: codeHash,
            attemptCount: attemptCount,
            createdAtUtc: createdAtUtc,
            expiresAtUtc: expiresAtUtc,
            completedAtUtc: completedAtUtc,
            revokedAtUtc: revokedAtUtc,
            version: version);
    }

    public PendingEmailRegistration CreateResendCopy(string newCodeHash, DateTime utcNow)
    {
        return new PendingEmailRegistration(
            id: Guid.NewGuid().ToString("N"),
            email: Email,
            fullName: FullName,
            passwordHash: PasswordHash,
            role: Role,
            phoneNumber: PhoneNumber,
            studentCode: StudentCode,
            preferredLanguage: PreferredLanguage,
            termsVersion: TermsVersion,
            termsAcceptedAtUtc: TermsAcceptedAtUtc,
            codeHash: newCodeHash,
            attemptCount: 0,
            createdAtUtc: utcNow,
            expiresAtUtc: utcNow.Add(DefaultExpiry),
            completedAtUtc: null,
            revokedAtUtc: null,
            version: 1);
    }

    public User MaterializeUser(DateTime utcNow)
    {
        return User.RegisterLocal(
            email: Email.Value,
            passwordHash: PasswordHash,
            fullName: FullName,
            role: Role,
            phoneNumber: PhoneNumber,
            studentCode: StudentCode,
            utcNow: utcNow,
            acceptedTerms: true,
            termsVersion: TermsVersion,
            termsAcceptedAtUtc: TermsAcceptedAtUtc);
    }

    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAtUtc;

    public bool IsActive(DateTime utcNow) => !IsCompleted && !IsRevoked && !IsExpired(utcNow);

    public int GetRemainingCooldownSeconds(DateTime utcNow)
    {
        var cooldownEnds = CreatedAtUtc.Add(ResendCooldown);
        if (utcNow >= cooldownEnds)
        {
            return 0;
        }

        return (int)Math.Ceiling((cooldownEnds - utcNow).TotalSeconds);
    }

    public bool RecordFailedAttempt(DateTime utcNow)
    {
        if (IsCompleted || IsRevoked)
        {
            return true;
        }

        AttemptCount++;
        if (AttemptCount >= MaxFailedAttempts)
        {
            RevokedAtUtc = utcNow;
            return true;
        }

        return false;
    }

    public void MarkCompleted(DateTime utcNow)
    {
        if (IsCompleted)
        {
            return;
        }

        if (IsRevoked)
        {
            throw new DomainValidationException("Cannot complete a revoked pending registration.");
        }

        CompletedAtUtc = utcNow;
    }

    public void Revoke(DateTime utcNow)
    {
        if (IsCompleted || IsRevoked)
        {
            return;
        }

        RevokedAtUtc = utcNow;
    }

    public void MarkPersisted()
    {
        Version++;
    }
}
