using System.Text.Json;
using System.Text.RegularExpressions;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

/// <summary>
/// Deterministic Development/test-only LLM adapter for US17 (BR-AI-05, US17 AC5).
/// Strictly respects <see cref="AiProviderRequest.Tools"/> and never emits tools outside the provided catalog.
/// </summary>
public sealed partial class MockAiAssistantProviderAdapter : IAiAssistantProviderPort
{
    public const string SimulateQuotaMarker = "__simulate_quota__";
    public const string SimulateUnavailableMarker = "__simulate_unavailable__";

    public Task<AiProviderResponse> GenerateTurnAsync(
        AiProviderRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var isEnglish = request.SystemPrompt.Contains("English (en-US)", StringComparison.OrdinalIgnoreCase);

        if (request.Messages.Count == 0)
        {
            return Task.FromResult(new AiProviderResponse(
                isEnglish
                    ? "How can I help you with RoomToRentRadar today?"
                    : "Tôi có thể giúp gì cho bạn trên RoomToRentRadar hôm nay?",
                Array.Empty<AiToolCallRequest>()));
        }

        var lastMessage = request.Messages[^1];

        // If the previous step was a tool result, synthesize a concise final response.
        if (lastMessage.Role == AiProviderMessageRole.Tool)
        {
            var toolName = lastMessage.ToolName ?? "tool";
            var summary = isEnglish
                ? $"I retrieved the latest data using '{toolName}'. Please review the results above or ask a follow-up question."
                : $"Tôi đã lấy dữ liệu mới nhất từ '{toolName}'. Bạn hãy xem kết quả bên trên hoặc hỏi thêm nếu cần nhé.";
            return Task.FromResult(new AiProviderResponse(summary, Array.Empty<AiToolCallRequest>()));
        }

        var text = lastMessage.Content ?? string.Empty;
        var lower = text.ToLowerInvariant();

        // Deterministic fault simulation hooks for automated testing & offline/quota fallback demos (BR-AI-04).
        if (lower.Contains(SimulateQuotaMarker, StringComparison.Ordinal))
        {
            throw new AiQuotaExceededException("Simulated LLM quota exceeded.");
        }

        if (lower.Contains(SimulateUnavailableMarker, StringComparison.Ordinal))
        {
            throw new AiProviderUnavailableException("Simulated LLM provider unavailable.");
        }

        var allowed = request.Tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // ---------------- Admin intents ----------------
        if (allowed.Contains("list_pending_landlords") &&
            (ContainsAny(lower, "pending landlord", "chủ trọ chờ", "chu tro cho", "verify landlord", "xác minh chủ trọ")))
        {
            return ToolCall("list_pending_landlords", new { pageSize = 10 });
        }

        if (allowed.Contains("list_open_reports") &&
            (ContainsAny(lower, "open report", "báo cáo", "bao cao", "abuse report", "tố cáo")))
        {
            return ToolCall("list_open_reports", new { pageSize = 10 });
        }

        if (allowed.Contains("get_admin_dashboard_summary") &&
            (ContainsAny(lower, "summary", "summarize", "tóm tắt", "tom tat", "dashboard", "tổng quan")))
        {
            return ToolCall("get_admin_dashboard_summary", new { });
        }

        if (allowed.Contains("navigate_admin_screen") &&
            (ContainsAny(lower, "moderation", "kiểm duyệt", "kiem duyet", "open report", "mở báo cáo")))
        {
            var screen = ContainsAny(lower, "report", "báo cáo") ? "moderation_reports" : "moderation_users";
            return ToolCall("navigate_admin_screen", new { screen });
        }

        // ---------------- Landlord intents ----------------
        if (allowed.Contains("change_listing_status") &&
            ContainsAny(lower, "rented", "đã cho thuê", "da cho thue", "unpublish", "ẩn tin", "an tin", "available", "mở lại", "còn trống"))
        {
            var targetStatus = ContainsAny(lower, "rented", "đã cho thuê", "da cho thue")
                ? "Rented"
                : ContainsAny(lower, "unpublish", "ẩn tin", "an tin")
                    ? "Unpublished"
                    : "Available";

            var roomId = ExtractIdToken(text) ?? "room-demo-1";
            return ToolCall("change_listing_status", new { roomId, targetStatus });
        }

        if (allowed.Contains("draft_house_rules") &&
            ContainsAny(lower, "house rule", "nội quy", "noi quy", "curfew", "giờ giấc"))
        {
            return ToolCall("draft_house_rules", new
            {
                quietHours = "22:00 - 06:00",
                curfew = "23:00",
                guestPolicy = "DaytimeOnly",
                cookingPolicy = "ElectricOnly",
                otherRules = isEnglish
                    ? "Keep common hallways clean and lock the main gate after 23:00."
                    : "Giữ vệ sinh hành lang chung và khóa cổng sau 23:00."
            });
        }

        if (allowed.Contains("draft_listing_info") &&
            ContainsAny(lower, "draft", "soạn nháp", "soan nhap", "viết mô tả", "viet mo ta", "tạo tin"))
        {
            return ToolCall("draft_listing_info", new
            {
                title = isEnglish
                    ? "Bright 20m2 student room near ICTU"
                    : "Phòng trọ sinh viên 20m² thoáng mát gần ICTU",
                description = isEnglish
                    ? "Clean self-contained room with AC, Wi-Fi, and motorbike parking, 5 minutes from ICTU."
                    : "Phòng khép kín sạch sẽ, có điều hòa, Wi-Fi, chỗ để xe máy, cách ICTU 5 phút.",
                monthlyRentVnd = 1800000,
                depositVnd = 1800000,
                areaM2 = 20.0,
                roomType = "BoardingRoom"
            });
        }

        if (allowed.Contains("list_my_listings") &&
            ContainsAny(lower, "my listing", "phòng của tôi", "phong cua toi", "danh sách phòng", "tin đăng của tôi"))
        {
            return ToolCall("list_my_listings", new { });
        }

        if (allowed.Contains("navigate_my_listings") &&
            ContainsAny(lower, "manage listing", "quản lý tin", "quan ly tin", "mở tin đăng"))
        {
            return ToolCall("navigate_my_listings", new { });
        }

        // ---------------- Guest & Student intents ----------------
        if (allowed.Contains("compare_rooms") &&
            ContainsAny(lower, "compare", "so sánh", "so sanh"))
        {
            return ToolCall("compare_rooms", new { roomIds = new[] { "room-demo-1", "room-demo-2" } });
        }

        if (allowed.Contains("navigate_student_screen") &&
            ContainsAny(lower, "saved", "đã lưu", "da luu", "yêu thích"))
        {
            return ToolCall("navigate_student_screen", new { screen = "saved" });
        }

        if (allowed.Contains("navigate_student_screen") &&
            ContainsAny(lower, "map", "bản đồ", "ban do"))
        {
            return ToolCall("navigate_student_screen", new { screen = "map" });
        }

        if (allowed.Contains("prefill_search_filters") &&
            ContainsAny(lower, "filter", "lọc", "loc", "pre-fill", "điền bộ lọc"))
        {
            var maxRent = ExtractMaxRentVnd(lower) ?? 2500000;
            return ToolCall("prefill_search_filters", new
            {
                maxRentVnd = maxRent,
                sort = "price_asc",
                targetScreen = "explore"
            });
        }

        if (allowed.Contains("search_rooms") &&
            ContainsAny(lower, "find", "search", "tìm", "tim", "phòng", "phong", "room", "ictu"))
        {
            var maxRent = ExtractMaxRentVnd(lower);
            return ToolCall("search_rooms", new
            {
                maxRentVnd = maxRent,
                sort = "price_asc"
            });
        }

        var fallbackReply = isEnglish
            ? "I cannot perform that action with your current role or I need more details. Try one of the suggested prompts below."
            : "Tôi chưa thể thực hiện yêu cầu này với vai trò hiện tại hoặc cần thêm thông tin. Bạn hãy thử một gợi ý bên dưới nhé.";

        return Task.FromResult(new AiProviderResponse(fallbackReply, Array.Empty<AiToolCallRequest>()));
    }

    private static Task<AiProviderResponse> ToolCall(string toolName, object arguments)
    {
        var json = JsonSerializer.Serialize(arguments);
        var call = new AiToolCallRequest(
            CallId: $"mock-{Guid.NewGuid():N}",
            ToolName: toolName,
            ArgumentsJson: json);

        return Task.FromResult(new AiProviderResponse(Text: null, ToolCalls: [call]));
    }

    private static bool ContainsAny(string text, params string[] keywords) =>
        keywords.Any(k => text.Contains(k, StringComparison.OrdinalIgnoreCase));

    private static long? ExtractMaxRentVnd(string lowerText)
    {
        var match = MillionRegex().Match(lowerText);
        if (!match.Success)
        {
            return null;
        }

        var raw = match.Groups[1].Value.Replace(',', '.');
        if (double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var millions) &&
            millions is > 0 and <= 50)
        {
            return (long)Math.Round(millions * 1_000_000);
        }

        return null;
    }

    private static string? ExtractIdToken(string text)
    {
        var match = RoomIdRegex().Match(text);
        return match.Success ? match.Value : null;
    }

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(?:m\b|tr\b|triệu|trieu|million)", RegexOptions.IgnoreCase)]
    private static partial Regex MillionRegex();

    [GeneratedRegex(@"\broom-[a-zA-Z0-9_-]+\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoomIdRegex();
}
