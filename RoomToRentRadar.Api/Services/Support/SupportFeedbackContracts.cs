using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Services.Support;

/// <summary>Cấu hình Trung tâm hỗ trợ (section "Support" — không bắt buộc, có giá trị mặc định).</summary>
public sealed class SupportOptions
{
    public const string SectionName = "Support";

    /// <summary>Hộp thư nhận góp ý — client KHÔNG được ghi đè.</summary>
    public string InboxEmail { get; set; } = "roomtorentradar.g3@gmail.com";

    public string Hotline { get; set; } = "1900 6868";

    public string HotlineHours { get; set; } = "08:00–21:00 hằng ngày";

    public string Zalo { get; set; } = "0984.112.999";

    /// <summary>Số góp ý tối đa mỗi email trong <see cref="RateLimitWindowMinutes"/> phút (chống spam).</summary>
    public int MaxFeedbackPerWindow { get; set; } = 5;

    public int RateLimitWindowMinutes { get; set; } = 60;
}

/// <summary>Chuyển góp ý tới hộp thư hỗ trợ (Gmail). Adapter để thay bằng SMTP/Gmail API khi có tài khoản.</summary>
public interface ISupportInboxSender
{
    Task SendAsync(SupportFeedbackDocument feedback, string inboxEmail, CancellationToken cancellationToken = default);
}

/// <summary>
/// Mặc định cho Development/demo: ghi log thay vì gửi mail thật (không lộ nội dung / email đầy đủ trong log).
/// </summary>
public sealed class LoggingSupportInboxSender(ILogger<LoggingSupportInboxSender> logger) : ISupportInboxSender
{
    public Task SendAsync(SupportFeedbackDocument feedback, string inboxEmail, CancellationToken cancellationToken = default)
    {
        logger.LogInformation(
            "Góp ý {TicketId} từ {MaskedEmail} ({Length} ký tự) đã chuyển tới {Inbox}.",
            feedback.Id,
            MaskEmail(feedback.Email),
            feedback.Content.Length,
            inboxEmail);
        return Task.CompletedTask;
    }

    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 1 ? "***" + email[Math.Max(at, 0)..] : $"{email[0]}***{email[at..]}";
    }
}

/// <summary>Vượt giới hạn gửi góp ý -> HTTP 429.</summary>
public sealed class SupportFeedbackRateLimitException(string message) : Exception(message);
