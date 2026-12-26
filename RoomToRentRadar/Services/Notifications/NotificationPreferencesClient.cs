using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class NotificationPreferencesClient : INotificationPreferencesClient
{
    private const string BaseEndpoint = "api/v1/notifications";

    private readonly IApiClient _apiClient;
    private readonly IDeleteApiClient _deleteApiClient;

    public NotificationPreferencesClient(
        IApiClient apiClient,
        IDeleteApiClient deleteApiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _deleteApiClient = deleteApiClient ?? throw new ArgumentNullException(nameof(deleteApiClient));
    }

    public async Task<UserNotificationSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var result = await _apiClient.GetAsync<UserNotificationSettingsModel>(
            $"{BaseEndpoint}/settings",
            cancellationToken);

        return result ?? new UserNotificationSettingsModel(true, 0, DateTimeOffset.UtcNow);
    }

    public async Task<UserNotificationSettingsModel> UpdateSettingsAsync(
        bool pushEnabled,
        CancellationToken cancellationToken = default)
    {
        var request = new UpdateNotificationSettingsRequestModel(pushEnabled);
        var updated = await _apiClient.PutAsync<UpdateNotificationSettingsRequestModel, UserNotificationSettingsModel>(
            $"{BaseEndpoint}/settings",
            request,
            cancellationToken);

        return updated ?? new UserNotificationSettingsModel(pushEnabled, 0, DateTimeOffset.UtcNow);
    }

    public async Task<long?> GetDeviceOwnershipVersionAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Push device token is required.", nameof(token));
        }

        var result = await _apiClient.GetAsync<PushDeviceOwnershipVersionModel>(
            $"{BaseEndpoint}/devices/version?token={Uri.EscapeDataString(token.Trim())}",
            cancellationToken);

        return result?.OwnershipVersion;
    }

    public async Task<PushDeviceRegistrationModel?> RegisterDeviceAsync(
        string token,
        PushPlatformModel platform,
        string? deviceName = null,
        CancellationToken cancellationToken = default)
    {
        var version = await GetDeviceOwnershipVersionAsync(token, cancellationToken);
        return await RegisterDeviceAsync(token, platform, deviceName, version, cancellationToken);
    }

    public Task<PushDeviceRegistrationModel?> RegisterDeviceAsync(
        string token,
        PushPlatformModel platform,
        string? deviceName,
        long? expectedOwnershipVersion,
        CancellationToken cancellationToken = default)
    {
        if (expectedOwnershipVersion is null or < 0)
        {
            throw new ArgumentException("A non-negative ownership version is required.", nameof(expectedOwnershipVersion));
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ArgumentException("Push device token is required.", nameof(token));
        }

        var request = new RegisterPushDeviceRequestModel(
            token.Trim(),
            platform,
            deviceName,
            expectedOwnershipVersion);
        return _apiClient.PostAsync<RegisterPushDeviceRequestModel, PushDeviceRegistrationModel>(
            $"{BaseEndpoint}/devices",
            request,
            cancellationToken);
    }

    public Task UnregisterDeviceAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return Task.CompletedTask;
        }

        return _deleteApiClient.DeleteAsync(
            $"{BaseEndpoint}/devices?token={Uri.EscapeDataString(token.Trim())}",
            cancellationToken);
    }

    public async Task<IReadOnlyList<AlertHistoryItemModel>> GetAlertHistoryAsync(
        int maxItems = 50,
        CancellationToken cancellationToken = default)
    {
        var clamped = Math.Clamp(maxItems, 1, 100);
        var result = await _apiClient.GetAsync<AlertHistoryListResultModel>(
            $"{BaseEndpoint}/alerts?maxItems={clamped}",
            cancellationToken);

        return result?.Items ?? Array.Empty<AlertHistoryItemModel>();
    }
}
