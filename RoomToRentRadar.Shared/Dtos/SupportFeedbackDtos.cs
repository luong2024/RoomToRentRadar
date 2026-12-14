using System.ComponentModel.DataAnnotations;

namespace RoomToRentRadar.Shared.Dtos;

/// <summary>Body của POST /api/v1/support/feedback (form "Gmail góp ý" — MAUI T15.4).</summary>
public sealed class SupportFeedbackRequest
{
    public const int MinContentLength = 10;
    public const int MaxContentLength = 2000;
    public const int MaxEmailLength = 254;

    /// <summary>Email liên hệ để bộ phận hỗ trợ phản hồi.</summary>
    [Required]
    [MaxLength(MaxEmailLength)]
    public string Email { get; set; } = string.Empty;

    /// <summary>Nội dung góp ý (10–2000 ký tự).</summary>
    [Required]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// Giữ tương thích với contract MAUI; server LUÔN gửi tới hộp thư hỗ trợ cấu hình sẵn
    /// (không cho client chọn người nhận để tránh lạm dụng gửi thư).
    /// </summary>
    public string? Recipient { get; set; }
}

/// <summary>Xác nhận đã tiếp nhận góp ý (HTTP 201).</summary>
public sealed class SupportFeedbackResponse
{
    public string TicketId { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public string Status { get; set; } = SupportFeedbackStatus.Received;

    public DateTimeOffset CreatedAt { get; set; }
}

public static class SupportFeedbackStatus
{
    /// <summary>Đã lưu và chuyển tới hộp thư hỗ trợ.</summary>
    public const string Received = "Received";

    /// <summary>Đã lưu nhưng chưa chuyển được tới hộp thư (sẽ gửi lại).</summary>
    public const string Queued = "Queued";
}

/// <summary>Một câu hỏi thường gặp (GET /api/v1/support/faq).</summary>
public sealed class SupportFaqItemDto
{
    public string Id { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;
}

/// <summary>Thông tin liên hệ hỗ trợ (tổng đài, Zalo, email) — US15 AC3.</summary>
public sealed class SupportContactInfoDto
{
    public string Hotline { get; set; } = string.Empty;

    public string HotlineHours { get; set; } = string.Empty;

    public string Zalo { get; set; } = string.Empty;

    public string SupportEmail { get; set; } = string.Empty;

    /// <summary>Đường dẫn API báo cáo tin đăng (US12) để mở nhanh từ Support Center.</summary>
    public string ReportListingPath { get; set; } = "/api/v1/listings/{listingId}/reports";
}

/// <summary>Một góp ý trong hộp thư hỗ trợ (chỉ Moderator/Admin xem).</summary>
public sealed class SupportFeedbackTicketDto
{
    public string TicketId { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public string? UserId { get; set; }

    public string Status { get; set; } = SupportFeedbackStatus.Received;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Response của GET /api/v1/support/feedback (Moderator/Admin).</summary>
public sealed class SupportFeedbackInboxResponse
{
    public int TotalCount { get; set; }

    public List<SupportFeedbackTicketDto> Items { get; set; } = [];
}
