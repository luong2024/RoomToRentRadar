using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Api.Models
{
    // ============================================================================
    // US08 / T08.1 — "M" of the MVC Web API: request/response DTOs for AlertsController.
    // Reuses ErrorResponse (AuthModels.cs) and RoomCardResponse (RoomListingModels.cs).
    // ============================================================================

    public sealed record SaveAlertRequest(
        int? Id,
        [Required(ErrorMessage = "Tên cảnh báo không được để trống.")]
        [StringLength(120, MinimumLength = 2, ErrorMessage = "Tên cảnh báo phải từ 2 đến 120 ký tự.")]
        string Name,
        decimal? MinPrice = null,
        decimal? MaxPrice = null,
        double? MinArea = null,
        double? MaxDistanceKm = null,
        string? RoomType = null,
        double? CenterLatitude = null,
        double? CenterLongitude = null,
        double? RadiusKm = null,
        string? PolygonJson = null,
        bool IsEnabled = true);

    public sealed record ToggleAlertRequest(bool IsEnabled);

    public sealed record AlertResponse(
        int Id,
        string Name,
        decimal? MinPrice,
        decimal? MaxPrice,
        double? MinArea,
        double? MaxDistanceKm,
        string? RoomType,
        double? CenterLatitude,
        double? CenterLongitude,
        double? RadiusKm,
        string PolygonJson,
        bool IsEnabled,
        int AlertsSentToday,
        int MaxDailyAlerts,
        int RemainingAlertsToday,
        string CreatedAt);

    public sealed record AlertNotificationsResponse(
        int UnreadCount,
        IReadOnlyList<RoomToRentRadar.Data.AlertNotification> Items);

    public sealed record AlertMatchBadgeResponse(
        int AlertId,
        string AlertName,
        int MatchingRoomCount,
        bool CanSendAlertToday,
        int RemainingQuotaToday,
        IReadOnlyList<RoomCardResponse> MatchingRooms);
}
