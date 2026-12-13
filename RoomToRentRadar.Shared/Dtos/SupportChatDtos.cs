namespace RoomToRentRadar.Shared.Dtos;

/// <summary>Giới hạn đầu vào chatbot tư vấn phòng (US15 T15.1) — dùng chung để app MAUI chặn trước khi gửi.</summary>
public static class SupportChatLimits
{
    public const int MaxMessageLength = 500;

    public const int MaxHistoryTurnLength = 1000;

    /// <summary>Số lượt hội thoại gần nhất được gửi kèm; lượt cũ hơn bị bỏ qua.</summary>
    public const int MaxHistoryTurns = 8;

    public const int MaxSuggestedListings = 3;
}

public static class SupportChatRoles
{
    public const string User = "user";
    public const string Assistant = "assistant";
}

/// <summary>Nguồn câu trả lời: "ai" (LLM viết) hoặc "rule" (sinh theo luật khi AI tắt/lỗi).</summary>
public static class SupportChatReplySource
{
    public const string Ai = "ai";
    public const string Rule = "rule";
}

/// <summary>Body POST /api/v1/support/chat.</summary>
public sealed class SupportChatRequest
{
    /// <summary>Câu hỏi mới của sinh viên (bắt buộc, tối đa 500 ký tự).</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Các lượt trước đó (role "user"/"assistant"), cũ trước mới sau.</summary>
    public List<SupportChatTurnDto> History { get; set; } = [];

    public string? CampusId { get; set; }
}

public sealed class SupportChatTurnDto
{
    public string Role { get; set; } = SupportChatRoles.User;

    public string Text { get; set; } = string.Empty;
}

public sealed class SupportChatResponse
{
    public string Reply { get; set; } = string.Empty;

    /// <summary>"ai" khi LLM trả lời, "rule" khi trả lời theo luật (AI tắt/lỗi).</summary>
    public string ReplySource { get; set; } = SupportChatReplySource.Rule;

    /// <summary>Tối đa 3 phòng thật (đã xác minh, còn trống) khớp câu hỏi — app hiển thị thành thẻ bấm được.</summary>
    public List<ListingCardDto> SuggestedListings { get; set; } = [];

    /// <summary>Tiêu chí hệ thống hiểu được từ câu hỏi, để app hiện "Đang tìm: dưới 2 triệu, gần trường…".</summary>
    public SupportChatCriteriaDto Criteria { get; set; } = new();

    public List<string> QuickPrompts { get; set; } = [];

    public DateTimeOffset GeneratedAt { get; set; }
}

public sealed class SupportChatCriteriaDto
{
    public decimal? MinRent { get; set; }

    public decimal? MaxRent { get; set; }

    public double? MaxDistanceMeters { get; set; }

    public string? RoomType { get; set; }

    public bool HasAny => MinRent is not null || MaxRent is not null || MaxDistanceMeters is not null || RoomType is not null;
}
