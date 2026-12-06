using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.UseCases.Chat;

public static class ChatTextSanitizer
{
    public const int MaxSenderNameLength = 120;
    public const string AiDisplayName = "Trợ lý AI RoomRadar";
    public const string SystemDisplayName = "Hệ thống";
    public const string DefaultAiReplyFallback =
        "Mình chưa thể tổng hợp đầy đủ câu trả lời lúc này. Bạn có thể bấm \"Gặp chủ nhà\" để được hỗ trợ trực tiếp nhé!";
    public const string DefaultAiHandoffReason = "AI đề xuất kết nối với chủ nhà";
    public const string DefaultStudentHandoffReason = "Sinh viên yêu cầu trao đổi trực tiếp với chủ nhà";

    public static string NormalizeMessageContent(string? content, string fallback)
    {
        var trimmed = content?.Trim();
        var value = string.IsNullOrWhiteSpace(trimmed) ? fallback : trimmed;
        return TruncateWithEllipsis(value, ChatRules.MaxMessageLength);
    }

    public static string NormalizeHandoffReason(string? reason, string fallback)
    {
        var trimmed = reason?.Trim();
        var value = string.IsNullOrWhiteSpace(trimmed) ? fallback : trimmed;
        return TruncateWithEllipsis(value, ChatRules.MaxHandoffReasonLength);
    }

    public static string NormalizeSenderName(string? name, string fallback)
    {
        var trimmed = name?.Trim();
        var value = string.IsNullOrWhiteSpace(trimmed) ? fallback : trimmed;
        return Truncate(value, MaxSenderNameLength);
    }

    public static string BuildWelcomeMessage(string studentName, Listing listing)
    {
        var safeStudentName = NormalizeSenderName(studentName, "bạn");
        var raw =
            $"Xin chào {safeStudentName}! Mình là trợ lý AI của RoomRadar. Mình đã nắm thông tin phòng \"{listing.Title}\" ({listing.Price:N0} đ/tháng tại {listing.Address}). Bạn cứ hỏi về giá, tiền cọc, tiện ích hoặc nội quy nhé — nếu cần thương lượng hay hẹn xem phòng, mình sẽ chuyển tiếp cho chủ nhà ngay!";
        return NormalizeMessageContent(raw, DefaultAiReplyFallback);
    }

    private static string TruncateWithEllipsis(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        var sliceLength = maxLength - 1;
        if (sliceLength > 0 && char.IsHighSurrogate(value[sliceLength - 1]))
        {
            sliceLength--;
        }

        var prefix = value[..Math.Max(0, sliceLength)].TrimEnd();
        return prefix.Length == 0
            ? value[..Math.Max(1, sliceLength)]
            : $"{prefix}…";
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        var sliceLength = maxLength;
        if (sliceLength > 0 && char.IsHighSurrogate(value[sliceLength - 1]))
        {
            sliceLength--;
        }

        var truncated = value[..Math.Max(1, sliceLength)].TrimEnd();
        return truncated.Length == 0 ? value[..Math.Max(1, sliceLength)] : truncated;
    }
}
