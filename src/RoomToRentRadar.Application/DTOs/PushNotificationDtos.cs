using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.DTOs;

public sealed record PushNotificationMessage(
    string Title,
    string Body,
    string? RoomId,
    Guid? SavedSearchId,
    IReadOnlyDictionary<string, string> Data);

/// <summary>
/// Standardized result returned by all IPushNotificationSender implementations (LSP).
/// </summary>
public sealed record PushDeliveryResult(
    PushDeliveryStatus Status,
    string? ProviderMessageId = null,
    string? ErrorMessage = null,
    bool IsInvalidToken = false,
    bool IsTransient = false)
{
    public bool IsSuccessful => Status is PushDeliveryStatus.Delivered or PushDeliveryStatus.Simulated;

    public static PushDeliveryResult Delivered(string? providerMessageId = null) =>
        new(PushDeliveryStatus.Delivered, providerMessageId);

    public static PushDeliveryResult Simulated(string? providerMessageId = null) =>
        new(PushDeliveryStatus.Simulated, providerMessageId);

    public static PushDeliveryResult Failed(string errorMessage, bool isInvalidToken = false, bool isTransient = false) =>
        new(PushDeliveryStatus.Failed, ProviderMessageId: null, ErrorMessage: errorMessage, IsInvalidToken: isInvalidToken, IsTransient: isTransient);
}

public sealed record RegisterPushDeviceCommand(
    string Token,
    PushPlatform Platform,
    string? DeviceName = null,
    long? ExpectedOwnershipVersion = null);

public sealed record PushDeviceOwnershipVersionDto(
    long OwnershipVersion);

public sealed record PushDeviceDto(
    string Id,
    PushPlatform Platform,
    string? DeviceName,
    bool IsActive,
    DateTimeOffset UpdatedAtUtc);

public sealed record UserNotificationSettingsDto(
    bool PushEnabled,
    int ActiveDeviceCount,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateNotificationSettingsCommand(
    bool PushEnabled);

public sealed record AlertHistoryItemDto(
    string AlertRecordId,
    Guid SavedSearchId,
    string SavedSearchName,
    string RoomId,
    string? RoomTitle,
    decimal? RoomPrice,
    string? RoomAddress,
    DateTimeOffset MatchedAtUtc,
    AlertDispatchStatus DispatchStatus,
    DateTimeOffset? DispatchedAtUtc);

public sealed record AlertHistoryListResultDto(
    IReadOnlyList<AlertHistoryItemDto> Items,
    int TotalCount);

public sealed record DispatchListingAlertsResultDto(
    string RoomId,
    int EvaluatedSavedSearches,
    int CandidatesCount,
    int SentCount,
    int SimulatedCount,
    int SkippedMutedCount,
    int FailedCount,
    int EvaluationFailedCount = 0);
