using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Domain.Entities;

/// <summary>
/// Stores a user's global notification preferences (US07 / T07.2).
/// </summary>
public sealed class UserNotificationSettings
{
    public Guid UserId { get; }
    public bool PushEnabled { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public string? ConcurrencyToken { get; set; }

    private UserNotificationSettings(
        Guid userId,
        bool pushEnabled,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken)
    {
        UserId = userId;
        PushEnabled = pushEnabled;
        UpdatedAtUtc = updatedAtUtc;
        ConcurrencyToken = concurrencyToken;
    }

    public static UserNotificationSettings CreateDefault(Guid userId, DateTimeOffset? nowUtc = null)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidNotificationSettingsException("UserId cannot be empty.");
        }

        return new UserNotificationSettings(
            userId,
            pushEnabled: true,
            updatedAtUtc: nowUtc ?? DateTimeOffset.UtcNow,
            concurrencyToken: null);
    }

    public static UserNotificationSettings Rehydrate(
        Guid userId,
        bool pushEnabled,
        DateTimeOffset updatedAtUtc,
        string? concurrencyToken = null)
    {
        if (userId == Guid.Empty)
        {
            throw new InvalidNotificationSettingsException("UserId cannot be empty.");
        }

        return new UserNotificationSettings(userId, pushEnabled, updatedAtUtc, concurrencyToken);
    }

    public void SetPushEnabled(bool enabled, DateTimeOffset nowUtc)
    {
        PushEnabled = enabled;
        UpdatedAtUtc = nowUtc;
    }
}
