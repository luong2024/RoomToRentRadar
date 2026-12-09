using System.Globalization;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// BR-AUTH-09 (T13.10): stores a hashed 6-digit email verification OTP with expiry, attempt limit,
/// resend cooldown metadata, and optimistic concurrency version.
/// </summary>
public sealed class EmailVerificationCode
{
    public const int CodeLength = 6;
    public const int DefaultExpiryMinutes = 10;
    public const int MaxFailedAttempts = 5;
    public const int ResendCooldownSeconds = 60;

    public static readonly TimeSpan DefaultExpiry = TimeSpan.FromMinutes(DefaultExpiryMinutes);
    public static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(ResendCooldownSeconds);

    public string Id { get; private set; }
    public string UserId { get; private set; }
    public string CodeHash { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime? UsedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public int Version { get; private set; }
    public string ConcurrencyToken => Version.ToString(CultureInfo.InvariantCulture);

    public bool IsUsed => UsedAtUtc.HasValue;
    public bool IsRevoked => RevokedAtUtc.HasValue;

    private EmailVerificationCode(
        string id,
        string userId,
        string codeHash,
        int attemptCount,
        DateTime createdAtUtc,
        DateTime expiresAtUtc,
        DateTime? usedAtUtc,
        DateTime? revokedAtUtc,
        int version)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new DomainValidationException("Verification code id is required.");
        }

        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("User id is required.");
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
        UserId = userId.Trim();
        CodeHash = codeHash.Trim();
        AttemptCount = attemptCount;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
        UsedAtUtc = usedAtUtc;
        RevokedAtUtc = revokedAtUtc;
        Version = version;
    }

    public static EmailVerificationCode Create(string userId, string codeHash, DateTime utcNow)
    {
        return new EmailVerificationCode(
            id: Guid.NewGuid().ToString("N"),
            userId: userId,
            codeHash: codeHash,
            attemptCount: 0,
            createdAtUtc: utcNow,
            expiresAtUtc: utcNow.Add(DefaultExpiry),
            usedAtUtc: null,
            revokedAtUtc: null,
            version: 1);
    }

    public static EmailVerificationCode Reconstitute(
        string id,
        string userId,
        string codeHash,
        int attemptCount,
        DateTime createdAtUtc,
        DateTime expiresAtUtc,
        DateTime? usedAtUtc,
        DateTime? revokedAtUtc,
        int version)
    {
        return new EmailVerificationCode(
            id,
            userId,
            codeHash,
            attemptCount,
            createdAtUtc,
            expiresAtUtc,
            usedAtUtc,
            revokedAtUtc,
            version);
    }

    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAtUtc;

    public bool IsActive(DateTime utcNow) => !IsUsed && !IsRevoked && !IsExpired(utcNow);

    public int GetRemainingCooldownSeconds(DateTime utcNow)
    {
        var cooldownEnds = CreatedAtUtc.Add(ResendCooldown);
        if (utcNow >= cooldownEnds)
        {
            return 0;
        }

        return (int)Math.Ceiling((cooldownEnds - utcNow).TotalSeconds);
    }

    /// <summary>
    /// Increments failed attempts. Returns <c>true</c> if the code has now reached
    /// <see cref="MaxFailedAttempts"/> and was automatically revoked.
    /// </summary>
    public bool RecordFailedAttempt(DateTime utcNow)
    {
        if (IsUsed || IsRevoked)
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

    public void MarkUsed(DateTime utcNow)
    {
        if (IsUsed)
        {
            return;
        }

        if (IsRevoked)
        {
            throw new DomainValidationException("Cannot consume a revoked verification code.");
        }

        UsedAtUtc = utcNow;
    }

    public void Revoke(DateTime utcNow)
    {
        if (IsUsed || IsRevoked)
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
