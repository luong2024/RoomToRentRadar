using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Models;

/// <summary>US15 / T15.2 — góp ý gửi tới hộp thư hỗ trợ (container SupportFeedback, Partition Key: /email).</summary>
public sealed class SupportFeedbackDocument
{
    public string Id { get; set; } = $"fb-{Guid.NewGuid():N}";

    /// <summary>Email đã chuẩn hóa chữ thường (partition key, dùng cho giới hạn tần suất).</summary>
    public string Email { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    /// <summary>Định danh người dùng nếu đã đăng nhập; null với khách.</summary>
    public string? UserId { get; set; }

    public string Status { get; set; } = SupportFeedbackStatus.Received;

    public DateTimeOffset CreatedAt { get; set; }
}
