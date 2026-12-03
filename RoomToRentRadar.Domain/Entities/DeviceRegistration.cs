using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Registered mobile device push token for a signed-in user (<c>docs/erd.md</c> §4.12, BR-ALR-06).
/// </summary>
public sealed class DeviceRegistration
{
    public const int MaxPushTokenLength = 4096;

    public Guid InstallationId { get; private set; }
    public string UserId { get; private set; }
    public string PushToken { get; private set; }
    public DevicePlatform Platform { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime LastSeenAtUtc { get; private set; }

    private DeviceRegistration(
        Guid installationId,
        string userId,
        string pushToken,
        DevicePlatform platform,
        DateTime createdAtUtc,
        DateTime lastSeenAtUtc)
    {
        InstallationId = installationId;
        UserId = userId;
        PushToken = pushToken;
        Platform = platform;
        CreatedAtUtc = createdAtUtc;
        LastSeenAtUtc = lastSeenAtUtc;
    }

    public static DeviceRegistration Create(
        Guid installationId,
        string userId,
        string pushToken,
        DevicePlatform platform,
        DateTime utcNow)
    {
        ValidateInstallationId(installationId);
        var normalizedUserId = ValidateUserId(userId);
        var normalizedToken = ValidatePushToken(pushToken);
        ValidatePlatform(platform);
        var now = EnsureUtc(utcNow);

        return new DeviceRegistration(
            installationId,
            normalizedUserId,
            normalizedToken,
            platform,
            now,
            now);
    }

    public static DeviceRegistration Rehydrate(
        Guid installationId,
        string userId,
        string pushToken,
        DevicePlatform platform,
        DateTime createdAtUtc,
        DateTime lastSeenAtUtc)
    {
        ValidateInstallationId(installationId);
        var normalizedUserId = ValidateUserId(userId);
        var normalizedToken = ValidatePushToken(pushToken);
        ValidatePlatform(platform);

        return new DeviceRegistration(
            installationId,
            normalizedUserId,
            normalizedToken,
            platform,
            EnsureUtc(createdAtUtc),
            EnsureUtc(lastSeenAtUtc));
    }

    public void Refresh(string userId, string pushToken, DevicePlatform platform, DateTime utcNow)
    {
        UserId = ValidateUserId(userId);
        PushToken = ValidatePushToken(pushToken);
        ValidatePlatform(platform);
        Platform = platform;
        LastSeenAtUtc = EnsureUtc(utcNow);
    }

    private static void ValidateInstallationId(Guid installationId)
    {
        if (installationId == Guid.Empty)
        {
            throw new DomainValidationException("InstallationId must be a non-empty UUID.", "VALIDATION_FAILED");
        }
    }

    private static string ValidateUserId(string userId)
    {
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainValidationException("UserId is required.", "VALIDATION_FAILED");
        }

        return userId.Trim();
    }

    private static string ValidatePushToken(string pushToken)
    {
        if (string.IsNullOrWhiteSpace(pushToken))
        {
            throw new DomainValidationException("PushToken is required.", "VALIDATION_FAILED");
        }

        var trimmed = pushToken.Trim();
        if (trimmed.Length > MaxPushTokenLength)
        {
            throw new DomainValidationException(
                $"PushToken must not exceed {MaxPushTokenLength} characters.",
                "VALIDATION_FAILED");
        }

        return trimmed;
    }

    private static void ValidatePlatform(DevicePlatform platform)
    {
        if (!Enum.IsDefined(platform))
        {
            throw new DomainValidationException("Unsupported device platform.", "VALIDATION_FAILED");
        }
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
}
