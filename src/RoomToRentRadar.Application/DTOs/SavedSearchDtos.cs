using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.DTOs;

public sealed record GeoPointDto(double Latitude, double Longitude);

public sealed record SavedSearchCriteriaDto(
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    double? MinArea = null,
    double? MaxArea = null,
    string? RoomType = null,
    string? Keyword = null,
    double? CenterLatitude = null,
    double? CenterLongitude = null,
    double? RadiusInKm = null,
    IReadOnlyList<GeoPointDto>? PolygonCoordinates = null,
    IReadOnlyList<string>? Amenities = null);

public sealed record AlertRuleDto(
    SavedSearchAlertStatus Status,
    int DailyLimit,
    int AlertsSentToday,
    int RemainingAlertsToday,
    DateTimeOffset? LastAlertSentAtUtc,
    DateTimeOffset? PausedAtUtc);

public sealed record SavedSearchDto(
    Guid Id,
    Guid UserId,
    string Name,
    SavedSearchCriteriaDto Criteria,
    AlertRuleDto AlertRule,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record SavedSearchListResultDto(
    IReadOnlyList<SavedSearchDto> Items,
    int TotalCount);

public sealed record CreateSavedSearchCommand(
    string Name,
    SavedSearchCriteriaDto Criteria,
    bool AlertEnabled = true,
    int DailyLimit = 3);

public sealed record UpdateSavedSearchCommand(
    string Name,
    SavedSearchCriteriaDto Criteria);

public sealed record UpdateSavedSearchAlertRuleCommand(
    SavedSearchAlertStatus? Status = null,
    int? DailyLimit = null);

public sealed record AlertDispatchCandidateDto(
    string AlertRecordId,
    Guid SavedSearchId,
    string SavedSearchName,
    Guid UserId,
    string RoomId,
    string RoomTitle,
    decimal RoomPrice,
    string RoomAddress,
    DateTimeOffset MatchedAtUtc,
    int RemainingAlertsToday);

public sealed record EvaluateListingAlertsResultDto(
    string RoomId,
    int EvaluatedSavedSearches,
    IReadOnlyList<AlertDispatchCandidateDto> AlertsToDispatch,
    int FailedSavedSearches = 0);
