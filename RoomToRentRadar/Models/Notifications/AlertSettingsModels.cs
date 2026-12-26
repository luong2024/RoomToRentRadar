using System.Text.Json.Serialization;

namespace RoomToRentRadar.Models.Notifications;

public enum SavedSearchAlertStatusModel
{
    Disabled = 0,
    Active = 1,
    Paused = 2
}

public enum PushPlatformModel
{
    Android = 0,
    iOS = 1,
    Windows = 2,
    Web = 3
}

public enum AlertDispatchStatusModel
{
    Pending = 0,
    Sent = 1,
    Failed = 2,
    Simulated = 3,
    Dispatching = 4
}

/// <summary>
/// Result of querying the native platform push provider (FCM/APNs/WNS) for a registration token.
/// Distinguishes real native tokens from simulated/unavailable states so fake tokens are never registered as real FCM devices.
/// </summary>
public sealed record PushTokenResult(
    string? Token,
    bool IsSimulated,
    bool IsAvailable)
{
    public static PushTokenResult Real(string token) => new(token, IsSimulated: false, IsAvailable: true);
    public static PushTokenResult Simulated(string token) => new(token, IsSimulated: true, IsAvailable: true);
    public static PushTokenResult Unavailable() => new(null, IsSimulated: false, IsAvailable: false);
}

public enum NotificationPermissionStatus
{
    Unknown = 0,
    Granted = 1,
    Denied = 2,
    Unsupported = 3
}

public sealed record SavedSearchGeoPointModel(
    [property: JsonPropertyName("latitude")] double Latitude,
    [property: JsonPropertyName("longitude")] double Longitude);

public sealed record SavedSearchCriteriaModel(
    [property: JsonPropertyName("minPrice")] decimal? MinPrice = null,
    [property: JsonPropertyName("maxPrice")] decimal? MaxPrice = null,
    [property: JsonPropertyName("minArea")] double? MinArea = null,
    [property: JsonPropertyName("maxArea")] double? MaxArea = null,
    [property: JsonPropertyName("roomType")] string? RoomType = null,
    [property: JsonPropertyName("keyword")] string? Keyword = null,
    [property: JsonPropertyName("centerLatitude")] double? CenterLatitude = null,
    [property: JsonPropertyName("centerLongitude")] double? CenterLongitude = null,
    [property: JsonPropertyName("radiusInKm")] double? RadiusInKm = null,
    [property: JsonPropertyName("polygonCoordinates")] IReadOnlyList<SavedSearchGeoPointModel>? PolygonCoordinates = null,
    [property: JsonPropertyName("amenities")] IReadOnlyList<string>? Amenities = null);

public sealed record AlertRuleModel(
    [property: JsonPropertyName("status")] SavedSearchAlertStatusModel Status,
    [property: JsonPropertyName("dailyLimit")] int DailyLimit,
    [property: JsonPropertyName("alertsSentToday")] int AlertsSentToday,
    [property: JsonPropertyName("remainingAlertsToday")] int RemainingAlertsToday,
    [property: JsonPropertyName("lastAlertSentAtUtc")] DateTimeOffset? LastAlertSentAtUtc,
    [property: JsonPropertyName("pausedAtUtc")] DateTimeOffset? PausedAtUtc);

public sealed record SavedSearchModel(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("userId")] Guid UserId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("criteria")] SavedSearchCriteriaModel Criteria,
    [property: JsonPropertyName("alertRule")] AlertRuleModel AlertRule,
    [property: JsonPropertyName("createdAtUtc")] DateTimeOffset CreatedAtUtc,
    [property: JsonPropertyName("updatedAtUtc")] DateTimeOffset UpdatedAtUtc);

public sealed record SavedSearchListResultModel(
    [property: JsonPropertyName("items")] IReadOnlyList<SavedSearchModel> Items,
    [property: JsonPropertyName("totalCount")] int TotalCount);

public sealed record UpdateSavedSearchAlertRuleRequestModel(
    [property: JsonPropertyName("status")] SavedSearchAlertStatusModel? Status = null,
    [property: JsonPropertyName("dailyLimit")] int? DailyLimit = null);

public sealed record CreateSavedSearchRequestModel(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("criteria")] SavedSearchCriteriaModel Criteria,
    [property: JsonPropertyName("alertEnabled")] bool AlertEnabled = true,
    [property: JsonPropertyName("dailyLimit")] int DailyLimit = 3);

public sealed record UpdateSavedSearchRequestModel(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("criteria")] SavedSearchCriteriaModel Criteria);

public sealed record UserNotificationSettingsModel(
    [property: JsonPropertyName("pushEnabled")] bool PushEnabled,
    [property: JsonPropertyName("activeDeviceCount")] int ActiveDeviceCount,
    [property: JsonPropertyName("updatedAtUtc")] DateTimeOffset UpdatedAtUtc);

public sealed record UpdateNotificationSettingsRequestModel(
    [property: JsonPropertyName("pushEnabled")] bool PushEnabled);

public sealed record RegisterPushDeviceRequestModel(
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("platform")] PushPlatformModel Platform,
    [property: JsonPropertyName("deviceName")] string? DeviceName = null,
    [property: JsonPropertyName("expectedOwnershipVersion")] long? ExpectedOwnershipVersion = null);

public sealed record PushDeviceOwnershipVersionModel(
    [property: JsonPropertyName("ownershipVersion")] long OwnershipVersion);

public sealed record PushDeviceRegistrationModel(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("platform")] PushPlatformModel Platform,
    [property: JsonPropertyName("deviceName")] string? DeviceName,
    [property: JsonPropertyName("isActive")] bool IsActive,
    [property: JsonPropertyName("updatedAtUtc")] DateTimeOffset UpdatedAtUtc);

public sealed record AlertHistoryItemModel(
    [property: JsonPropertyName("alertRecordId")] string AlertRecordId,
    [property: JsonPropertyName("savedSearchId")] Guid SavedSearchId,
    [property: JsonPropertyName("savedSearchName")] string SavedSearchName,
    [property: JsonPropertyName("roomId")] string RoomId,
    [property: JsonPropertyName("roomTitle")] string? RoomTitle,
    [property: JsonPropertyName("roomPrice")] decimal? RoomPrice,
    [property: JsonPropertyName("roomAddress")] string? RoomAddress,
    [property: JsonPropertyName("matchedAtUtc")] DateTimeOffset MatchedAtUtc,
    [property: JsonPropertyName("dispatchStatus")] AlertDispatchStatusModel DispatchStatus,
    [property: JsonPropertyName("dispatchedAtUtc")] DateTimeOffset? DispatchedAtUtc);

public sealed record AlertHistoryListResultModel(
    [property: JsonPropertyName("items")] IReadOnlyList<AlertHistoryItemModel> Items,
    [property: JsonPropertyName("totalCount")] int TotalCount);
