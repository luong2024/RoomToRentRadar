namespace RoomToRentRadar.Shared.Dtos;

/// <summary>
/// Thông báo đẩy khi có phòng trọ mới được duyệt khớp với tìm kiếm đã lưu (US07 / T07.2).
/// </summary>
public sealed class PushNotificationDto
{
    public string NotificationId { get; set; } = string.Empty;
    public string UserId { get; set; } = string.Empty;
    public string SavedSearchId { get; set; } = string.Empty;
    public string SavedSearchName { get; set; } = string.Empty;
    public string ListingId { get; set; } = string.Empty;
    public string ListingTitle { get; set; } = string.Empty;
    public decimal Rent { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTimeOffset SentAt { get; set; }
}
