using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Segregated client contract (ISP) for global notification settings, push device registration, and alert history.
/// </summary>
public interface INotificationPreferencesClient
{
    Task<UserNotificationSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<UserNotificationSettingsModel> UpdateSettingsAsync(
        bool pushEnabled,
        CancellationToken cancellationToken = default);

    Task<long?> GetDeviceOwnershipVersionAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<long?>(null);

    Task<PushDeviceRegistrationModel?> RegisterDeviceAsync(
        string token,
        PushPlatformModel platform,
        string? deviceName = null,
        CancellationToken cancellationToken = default);

    Task<PushDeviceRegistrationModel?> RegisterDeviceAsync(
        string token,
        PushPlatformModel platform,
        string? deviceName,
        long? expectedOwnershipVersion,
        CancellationToken cancellationToken = default) =>
        RegisterDeviceAsync(token, platform, deviceName, cancellationToken);

    Task UnregisterDeviceAsync(string token, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AlertHistoryItemModel>> GetAlertHistoryAsync(
        int maxItems = 50,
        CancellationToken cancellationToken = default);
}
