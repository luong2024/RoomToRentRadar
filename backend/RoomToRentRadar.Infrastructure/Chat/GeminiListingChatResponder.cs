using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.Timeout;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Infrastructure.Chat;

public sealed class GeminiListingChatResponder(
    HttpClient httpClient,
    IOptions<ChatAiOptions> optionsAccessor,
    ILogger<GeminiListingChatResponder> logger) : IListingChatAiResponder
{
    private const string ApiKeyHeaderName = "x-goog-api-key";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AiChatReply> GenerateReplyAsync(
        ListingChatContext context,
        string userMessage,
        CancellationToken cancellationToken)
    {
        var options = optionsAccessor.Value;
        var apiKey = options.GeminiApiKey?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return BuildFallbackReply(context, userMessage);
        }

        var timeoutSeconds = Math.Clamp(options.TimeoutSeconds, 1, 120);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            var model = string.IsNullOrWhiteSpace(options.Model) ? "gemini-3.5-flash-lite" : options.Model.Trim();
            var requestUri = $"v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

            var payload = BuildGeminiRequest(context, userMessage, options);
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = JsonContent.Create(payload, options: JsonOptions)
            };
            request.Headers.Add(ApiKeyHeaderName, apiKey);

            using var response = await httpClient.SendAsync(request, timeoutCts.Token);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Gemini API returned status {StatusCode} for listing {ListingId}; falling back to rule-based reply.",
                    (int)response.StatusCode,
                    context.ListingId);
                return BuildFallbackReply(context, userMessage);
            }

            var body = await response.Content.ReadFromJsonAsync<GeminiGenerateContentResponse>(JsonOptions, timeoutCts.Token);
            var text = body?.Candidates?
                .FirstOrDefault()?.Content?.Parts?
                .FirstOrDefault()?.Text;

            if (string.IsNullOrWhiteSpace(text))
            {
                return BuildFallbackReply(context, userMessage);
            }

            var parsed = TryParseStructuredReply(text);
            if (parsed is not null)
            {
                return parsed;
            }

            return new AiChatReply(text.Trim(), false, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            logger.LogWarning(
                ex,
                "Gemini API call timed out after {TimeoutSeconds}s for listing {ListingId}; falling back to rule-based reply.",
                timeoutSeconds,
                context.ListingId);
            return BuildFallbackReply(context, userMessage);
        }
        catch (TimeoutRejectedException ex)
        {
            logger.LogWarning(
                ex,
                "Gemini API call timed out for listing {ListingId}; falling back to rule-based reply.",
                context.ListingId);
            return BuildFallbackReply(context, userMessage);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            logger.LogWarning(
                ex,
                "Gemini API call failed for listing {ListingId}; falling back to rule-based reply.",
                context.ListingId);
            return BuildFallbackReply(context, userMessage);
        }
    }

    private static object BuildGeminiRequest(
        ListingChatContext context,
        string userMessage,
        ChatAiOptions options)
    {
        var systemInstruction = BuildSystemPrompt(context);
        var contents = new List<object>();

        foreach (var msg in context.RecentMessages)
        {
            if (msg.Role == ChatSenderRole.System)
            {
                continue;
            }

            var role = msg.Role == ChatSenderRole.AiAssistant ? "model" : "user";
            contents.Add(new
            {
                role,
                parts = new[] { new { text = msg.Content } }
            });
        }

        if (contents.Count == 0 || !string.Equals(context.RecentMessages.LastOrDefault()?.Content, userMessage, StringComparison.Ordinal))
        {
            contents.Add(new
            {
                role = "user",
                parts = new[] { new { text = userMessage } }
            });
        }

        return new
        {
            system_instruction = new
            {
                parts = new[] { new { text = systemInstruction } }
            },
            contents,
            generationConfig = new
            {
                temperature = 0.3,
                maxOutputTokens = Math.Clamp(options.MaxOutputTokens, 150, 1000),
                responseMimeType = "application/json"
            }
        };
    }

    private static string BuildSystemPrompt(ListingChatContext context)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Bạn là Trợ lý AI của RoomRadar hỗ trợ sinh viên tìm hiểu thông tin phòng trọ.");
        sb.AppendLine("CHỈ sử dụng dữ liệu phòng trọ dưới đây để trả lời. Không tự bịa thông tin không có trong dữ liệu.");
        sb.AppendLine("Trả lời bằng tiếng Việt, ngắn gọn, thân thiện, rõ ràng.");
        sb.AppendLine("Nếu sinh viên hỏi về: thương lượng giá/cọc, đặt lịch xem phòng trực tiếp, tình trạng phòng trống tức thời, hoặc thông tin KHÔNG có trong dữ liệu, hãy trả lời lịch sự và đặt suggest_handoff = true để kết nối với chủ nhà.");
        sb.AppendLine($"Bắt buộc trả về đúng JSON object theo schema: {{\"reply\": string, \"suggest_handoff\": boolean, \"handoff_reason\": string | null}}. Giới hạn reply tối đa {ChatRules.MaxMessageLength} ký tự, handoff_reason tối đa {ChatRules.MaxHandoffReasonLength} ký tự.");
        sb.AppendLine();
        sb.AppendLine("=== DỮ LIỆU PHÒNG TRỌ TỪ DATABASE ===");
        sb.AppendLine($"- Tiêu đề: {context.Title}");
        sb.AppendLine($"- Chủ nhà: {context.LandlordName}");
        sb.AppendLine($"- Giá thuê: {context.Price:N0} đ/tháng");
        sb.AppendLine($"- Tiền cọc: {context.Deposit:N0} đ");
        sb.AppendLine($"- Diện tích: {context.AreaM2:0.#} m²");
        sb.AppendLine($"- Loại phòng: {context.RoomType} ({context.Bedrooms} phòng ngủ)");
        sb.AppendLine($"- Địa chỉ: {context.Address}");
        sb.AppendLine($"- Trạng thái tin: {context.Status}");
        if (!string.IsNullOrWhiteSpace(context.Description))
        {
            sb.AppendLine($"- Mô tả: {context.Description}");
        }

        if (context.Amenities.Count > 0)
        {
            sb.AppendLine($"- Tiện ích: {string.Join(", ", context.Amenities)}");
        }

        if (context.Rules.Count > 0)
        {
            sb.AppendLine($"- Quy định: {string.Join("; ", context.Rules)}");
        }

        if (context.HouseRules is not null)
        {
            var hr = context.HouseRules;
            sb.AppendLine("- Nội quy chi tiết:");
            if (!string.IsNullOrWhiteSpace(hr.QuietHours)) sb.AppendLine($"  + Giờ yên tĩnh: {hr.QuietHours}");
            if (!string.IsNullOrWhiteSpace(hr.GuestPolicy)) sb.AppendLine($"  + Khách đến thăm: {hr.GuestPolicy}");
            if (!string.IsNullOrWhiteSpace(hr.CookingRules)) sb.AppendLine($"  + Nấu ăn: {hr.CookingRules}");
            if (!string.IsNullOrWhiteSpace(hr.ParkingRules)) sb.AppendLine($"  + Gửi xe: {hr.ParkingRules}");
        }

        return sb.ToString();
    }

    private static AiChatReply? TryParseStructuredReply(string rawText)
    {
        var json = rawText.Trim();
        if (json.StartsWith("```", StringComparison.Ordinal))
        {
            var firstBrace = json.IndexOf('{');
            var lastBrace = json.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                json = json[firstBrace..(lastBrace + 1)];
            }
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<StructuredAiOutput>(json, JsonOptions);
            if (parsed is null || string.IsNullOrWhiteSpace(parsed.Reply))
            {
                return null;
            }

            return new AiChatReply(
                parsed.Reply.Trim(),
                parsed.SuggestHandoff,
                string.IsNullOrWhiteSpace(parsed.HandoffReason) ? null : parsed.HandoffReason.Trim());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static AiChatReply BuildFallbackReply(ListingChatContext context, string userMessage)
    {
        var lower = userMessage.ToLowerInvariant();

        if (ContainsAny(lower, "xem phòng", "lịch hẹn", "hẹn", "thương lượng", "bớt giá", "giảm giá", "gặp chủ", "chủ nhà", "còn phòng"))
        {
            return new AiChatReply(
                $"Thông tin này cần xác nhận trực tiếp với chủ nhà ({context.LandlordName}). Mình đã chuyển yêu cầu để chủ nhà sớm phản hồi bạn nhé!",
                SuggestHandoff: true,
                HandoffReason: "Sinh viên cần trao đổi trực tiếp với chủ nhà về lịch xem phòng / thương lượng / tình trạng phòng.");
        }

        if (ContainsAny(lower, "giá", "thuê", "cọc", "tiền"))
        {
            return new AiChatReply(
                $"Phòng \"{context.Title}\" có giá thuê {context.Price:N0} đ/tháng và tiền cọc {context.Deposit:N0} đ. Nếu bạn cần hỏi thêm về chi phí điện nước hoặc thương lượng, hãy bấm \"Chuyển cho chủ nhà\" nhé!",
                SuggestHandoff: false);
        }

        if (ContainsAny(lower, "diện tích", "bao nhiêu m", "rộng", "loại phòng", "phòng ngủ", "địa chỉ", "ở đâu"))
        {
            return new AiChatReply(
                $"Phòng có diện tích {context.AreaM2:0.#} m², loại {context.RoomType} ({context.Bedrooms} phòng ngủ), tại địa chỉ: {context.Address}.",
                SuggestHandoff: false);
        }

        if (ContainsAny(lower, "tiện ích", "wifi", "máy lạnh", "điều hòa", "máy giặt", "giữ xe", "nội thất"))
        {
            var amenitiesText = context.Amenities.Count > 0
                ? $"Các tiện ích hiện có của phòng: {string.Join(", ", context.Amenities)}."
                : "Tin đăng chưa liệt kê chi tiết danh sách tiện ích.";
            return new AiChatReply(amenitiesText, SuggestHandoff: context.Amenities.Count == 0);
        }

        if (ContainsAny(lower, "nội quy", "thú cưng", "chó", "mèo", "nấu ăn", "giờ", "khách", "gửi xe", "xe"))
        {
            if (context.HouseRules is not null)
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(context.HouseRules.QuietHours))
                    parts.Add($"Giờ yên tĩnh: {context.HouseRules.QuietHours}");
                if (!string.IsNullOrWhiteSpace(context.HouseRules.GuestPolicy))
                    parts.Add($"Khách: {context.HouseRules.GuestPolicy}");
                if (!string.IsNullOrWhiteSpace(context.HouseRules.CookingRules))
                    parts.Add($"Nấu ăn: {context.HouseRules.CookingRules}");
                if (!string.IsNullOrWhiteSpace(context.HouseRules.ParkingRules))
                    parts.Add($"Gửi xe: {context.HouseRules.ParkingRules}");

                if (parts.Count > 0)
                {
                    return new AiChatReply($"Nội quy phòng: {string.Join("; ", parts)}.", SuggestHandoff: false);
                }
            }

            if (context.Rules.Count > 0)
            {
                return new AiChatReply($"Quy định phòng: {string.Join("; ", context.Rules)}.", SuggestHandoff: false);
            }

            return new AiChatReply(
                "Tin đăng chưa có nội quy chi tiết cho mục này. Mình đã chuyển cho chủ nhà để giải đáp chính xác giúp bạn!",
                SuggestHandoff: true,
                HandoffReason: "Hỏi nội quy chưa có trong dữ liệu tin đăng.");
        }

        return new AiChatReply(
            $"Phòng \"{context.Title}\" giá {context.Price:N0} đ/tháng, cọc {context.Deposit:N0} đ, diện tích {context.AreaM2:0.#} m² tại {context.Address}. Bạn muốn hỏi thêm về tiện ích, nội quy hay kết nối trực tiếp với chủ nhà không?",
            SuggestHandoff: false);
    }

    private static bool ContainsAny(string text, params string[] keywords) =>
        keywords.Any(k => text.Contains(k, StringComparison.Ordinal));

    private sealed class StructuredAiOutput
    {
        [JsonPropertyName("reply")]
        public string? Reply { get; set; }

        [JsonPropertyName("suggest_handoff")]
        public bool SuggestHandoff { get; set; }

        [JsonPropertyName("handoff_reason")]
        public string? HandoffReason { get; set; }
    }

    private sealed class GeminiGenerateContentResponse
    {
        [JsonPropertyName("candidates")]
        public List<GeminiCandidate>? Candidates { get; set; }
    }

    private sealed class GeminiCandidate
    {
        [JsonPropertyName("content")]
        public GeminiContent? Content { get; set; }
    }

    private sealed class GeminiContent
    {
        [JsonPropertyName("parts")]
        public List<GeminiPart>? Parts { get; set; }
    }

    private sealed class GeminiPart
    {
        [JsonPropertyName("text")]
        public string? Text { get; set; }
    }
}
