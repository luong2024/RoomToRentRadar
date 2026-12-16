using System.Text.Json;
using System.Text.RegularExpressions;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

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
                    : "TÃ´i cÃ³ thá»ƒ giÃºp gÃ¬ cho báº¡n trÃªn RoomToRentRadar hÃ´m nay?",
                Array.Empty<AiToolCallRequest>()));
        }

        var lastMessage = request.Messages[^1];

        if (lastMessage.Role == AiProviderMessageRole.Tool)
        {
            var toolName = lastMessage.ToolName ?? "tool";
            var summary = isEnglish
                ? $"I retrieved the latest data using '{toolName}'. Please review the results above or ask a follow-up question."
                : $"TÃ´i Ä‘Ã£ láº¥y dá»¯ liá»‡u má»›i nháº¥t tá»« '{toolName}'. Báº¡n hÃ£y xem káº¿t quáº£ bÃªn trÃªn hoáº·c há»i thÃªm náº¿u cáº§n nhÃ©.";
            return Task.FromResult(new AiProviderResponse(summary, Array.Empty<AiToolCallRequest>()));
        }

        var text = lastMessage.Content ?? string.Empty;
        var lower = text.ToLowerInvariant();

        if (lower.Contains(SimulateQuotaMarker, StringComparison.Ordinal))
        {
            throw new AiQuotaExceededException("Simulated LLM quota exceeded.");
        }

        if (lower.Contains(SimulateUnavailableMarker, StringComparison.Ordinal))
        {
            throw new AiProviderUnavailableException("Simulated LLM provider unavailable.");
        }

        var allowed = request.Tools.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (allowed.Contains("list_pending_landlords") &&
            (ContainsAny(lower, "pending landlord", "chá»§ trá» chá»", "chu tro cho", "verify landlord", "xÃ¡c minh chá»§ trá»")))
        {
            return ToolCall("list_pending_landlords", new { pageSize = 10 });
        }

        if (allowed.Contains("list_open_reports") &&
            (ContainsAny(lower, "open report", "bÃ¡o cÃ¡o", "bao cao", "abuse report", "tá»‘ cÃ¡o")))
        {
            return ToolCall("list_open_reports", new { pageSize = 10 });
        }

        if (allowed.Contains("get_admin_dashboard_summary") &&
            (ContainsAny(lower, "summary", "summarize", "tÃ³m táº¯t", "tom tat", "dashboard", "tá»•ng quan")))
        {
            return ToolCall("get_admin_dashboard_summary", new { });
        }

        if (allowed.Contains("navigate_admin_screen") &&
            (ContainsAny(lower, "moderation", "kiá»ƒm duyá»‡t", "kiem duyet", "open report", "má»Ÿ bÃ¡o cÃ¡o")))
        {
            var screen = ContainsAny(lower, "report", "bÃ¡o cÃ¡o") ? "moderation_reports" : "moderation_users";
            return ToolCall("navigate_admin_screen", new { screen });
        }

        if (allowed.Contains("change_listing_status") &&
            ContainsAny(lower, "rented", "Ä‘Ã£ cho thuÃª", "da cho thue", "unpublish", "áº©n tin", "an tin", "available", "má»Ÿ láº¡i", "cÃ²n trá»‘ng"))
        {
            var targetStatus = ContainsAny(lower, "rented", "Ä‘Ã£ cho thuÃª", "da cho thue")
                ? "Rented"
                : ContainsAny(lower, "unpublish", "áº©n tin", "an tin")
                    ? "Unpublished"
                    : "Available";

            var roomId = ExtractIdToken(text) ?? "room-demo-1";
            return ToolCall("change_listing_status", new { roomId, targetStatus });
        }

        if (allowed.Contains("draft_house_rules") &&
            ContainsAny(lower, "house rule", "ná»™i quy", "noi quy", "curfew", "giá» giáº¥c"))
        {
            return ToolCall("draft_house_rules", new
            {
                quietHours = "22:00 - 06:00",
                curfew = "23:00",
                guestPolicy = "DaytimeOnly",
                cookingPolicy = "ElectricOnly",
                otherRules = isEnglish
                    ? "Keep common hallways clean and lock the main gate after 23:00."
                    : "Giá»¯ vá»‡ sinh hÃ nh lang chung vÃ  khÃ³a cá»•ng sau 23:00."
            });
        }

        if (allowed.Contains("draft_listing_info") &&
            ContainsAny(lower, "draft", "soáº¡n nhÃ¡p", "soan nhap", "viáº¿t mÃ´ táº£", "viet mo ta", "táº¡o tin"))
        {
            return ToolCall("draft_listing_info", new
            {
                title = isEnglish
                    ? "Bright 20m2 student room near ICTU"
                    : "PhÃ²ng trá» sinh viÃªn 20mÂ² thoÃ¡ng mÃ¡t gáº§n ICTU",
                description = isEnglish
                    ? "Clean self-contained room with AC, Wi-Fi, and motorbike parking, 5 minutes from ICTU."
                    : "PhÃ²ng khÃ©p kÃ­n sáº¡ch sáº½, cÃ³ Ä‘iá»u hÃ²a, Wi-Fi, chá»— Ä‘á»ƒ xe mÃ¡y, cÃ¡ch ICTU 5 phÃºt.",
                monthlyRentVnd = 1800000,
                depositVnd = 1800000,
                areaM2 = 20.0,
                roomType = "BoardingRoom"
            });
        }

        if (allowed.Contains("list_my_listings") &&
            ContainsAny(lower, "my listing", "phÃ²ng cá»§a tÃ´i", "phong cua toi", "danh sÃ¡ch phÃ²ng", "tin Ä‘Äƒng cá»§a tÃ´i"))
        {
            return ToolCall("list_my_listings", new { });
        }

        if (allowed.Contains("navigate_my_listings") &&
            ContainsAny(lower, "manage listing", "quáº£n lÃ½ tin", "quan ly tin", "má»Ÿ tin Ä‘Äƒng"))
        {
            return ToolCall("navigate_my_listings", new { });
        }

        if (allowed.Contains("compare_rooms") &&
            ContainsAny(lower, "compare", "so sÃ¡nh", "so sanh"))
        {
            return ToolCall("compare_rooms", new { roomIds = new[] { "room-demo-1", "room-demo-2" } });
        }

        if (allowed.Contains("navigate_student_screen") &&
            ContainsAny(lower, "saved", "Ä‘Ã£ lÆ°u", "da luu", "yÃªu thÃ­ch"))
        {
            return ToolCall("navigate_student_screen", new { screen = "saved" });
        }

        if (allowed.Contains("navigate_student_screen") &&
            ContainsAny(lower, "map", "báº£n Ä‘á»“", "ban do"))
        {
            return ToolCall("navigate_student_screen", new { screen = "map" });
        }

        if (allowed.Contains("prefill_search_filters") &&
            ContainsAny(lower, "filter", "lá»c", "loc", "pre-fill", "Ä‘iá»n bá»™ lá»c"))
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
            ContainsAny(lower, "find", "search", "tÃ¬m", "tim", "phÃ²ng", "phong", "room", "ictu"))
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
            : "TÃ´i chÆ°a thá»ƒ thá»±c hiá»‡n yÃªu cáº§u nÃ y vá»›i vai trÃ² hiá»‡n táº¡i hoáº·c cáº§n thÃªm thÃ´ng tin. Báº¡n hÃ£y thá»­ má»™t gá»£i Ã½ bÃªn dÆ°á»›i nhÃ©.";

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

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(?:m\b|tr\b|triá»‡u|trieu|million)", RegexOptions.IgnoreCase)]
    private static partial Regex MillionRegex();

    [GeneratedRegex(@"\broom-[a-zA-Z0-9_-]+\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoomIdRegex();
}
