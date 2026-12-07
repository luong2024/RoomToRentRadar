using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Represents a user's registered mobile/desktop device token for push notifications (US07 / T07.2).
/// </summary>
public sealed class PushDeviceRegistration
{
    public const int MaxTokenLength = 512;
    public const int MaxDeviceNameLength = 100;

    public string Id { get; }
    public Guid UserId { get; }
    public string Token { get; }
    public PushPlatform Platform { get; private set; }
    public string? DeviceName { get; private set; }
    public bool IsActive { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string? ConcurrencyToken { get; set; }

    private PushDeviceRegistration(
        string id,
        Guid userId,
        string token,
        PushPlatform platform,
        string? deviceName,
        bool isActive,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken)
    {
        Id = id;
        UserId = userId;
        Token = token;
        Platform = platform;
        DeviceName = deviceName;
        IsActive = isActive;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
        ConcurrencyToken = concurrencyToken;
    }

    public static PushDeviceRegistration Create(
        Guid userId,
        string token,
        PushPlatform platform,
        string? deviceName = null,
        DateTimeOffset? nowUtc = null)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidPushDeviceException("UserId cannot be empty.");
        }

        var normalizedToken = ValidateAndNormalizeToken(token);
        ValidatePlatform(platform);
        var normalizedDeviceName = NormalizeDeviceName(deviceName);
        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;

        return new PushDeviceRegistration(
            id: BuildId(userId, normalizedToken),
            userId: userId,
            token: normalizedToken,
            platform: platform,
            deviceName: normalizedDeviceName,
            isActive: true,
            createdAtUtc: timestamp,
            updatedAtUtc: timestamp,
            concurrencyToken: null);
    }

    public static PushDeviceRegistration Rehydrate(
        string id,
        Guid userId,
        string token,
        PushPlatform platform,
        string? deviceName,
        bool isActive,
        DateTimeOffset createdAtUtc,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidPushDeviceException("Push device registration Id is required.");
        }

        if (userId == Guid.Empty)
        {
            throw new InvalidPushDeviceException("UserId cannot be empty.");
        }

        var normalizedToken = ValidateAndNormalizeToken(token);
        ValidatePlatform(platform);

        return new PushDeviceRegistration(
            id.Trim(),
            userId,
            normalizedToken,
            platform,
            NormalizeDeviceName(deviceName),
            isActive,
            createdAtUtc,
            updatedAtUtc,
            concurrencyToken);
    }

    public void Refresh(PushPlatform platform, string? deviceName, DateTimeOffset nowUtc)
    {
        ValidatePlatform(platform);
        Platform = platform;
        DeviceName = NormalizeDeviceName(deviceName);
        IsActive = true;
        UpdatedAtUtc = nowUtc;
    }

    public void Deactivate(DateTimeOffset nowUtc)
    {
        IsActive = false;
        UpdatedAtUtc = nowUtc;
    }

    public static string BuildId(Guid userId, string token)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidPushDeviceException("UserId cannot be empty.");
        }

        var normalizedToken = ValidateAndNormalizeToken(token);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:D}:{normalizedToken}"));
        var hashHex = Convert.ToHexString(hashBytes).ToLowerInvariant();
        return $"{userId:D}:{hashHex[..24]}";
    }

    /// <summary>
    /// Computes a deterministic SHA-256 hash of a normalized device token for single-owner lease keys.
    /// </summary>
    public static string ComputeTokenHash(string token)
    {
        var normalizedToken = ValidateAndNormalizeToken(token);
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedToken));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static string ValidateAndNormalizeToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new InvalidPushDeviceException("Push device token is required.");
        }

        var trimmed = token.Trim();
        if (trimmed.Length > MaxTokenLength)
        {
            throw new InvalidPushDeviceException($"Push device token must not exceed {MaxTokenLength} characters.");
        }

        return trimmed;
    }

    private static void ValidatePlatform(PushPlatform platform)
    {
        if (!Enum.IsDefined(platform))
        {
            throw new InvalidPushDeviceException($"Push platform '{platform}' is not valid.");
        }
    }

    private static string? NormalizeDeviceName(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return null;
        }

        var trimmed = deviceName.Trim();
        return trimmed.Length <= MaxDeviceNameLength ? trimmed : trimmed[..MaxDeviceNameLength];
    }
}
