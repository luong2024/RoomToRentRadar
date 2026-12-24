using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace RoomToRentRadar.Api.Services.Ai;

/// <summary>
/// Gọi Google AI Studio (Gemini REST API). Mọi lỗi mạng, timeout hoặc cấu hình thiếu đều trả <c>null</c>
/// để service tự fallback sang câu trả lời theo luật (không bao giờ ghi API key vào log).
/// </summary>
public sealed class GeminiAiTextGenerator(
    HttpClient httpClient,
    IOptions<AiOptions> options,
    ILogger<GeminiAiTextGenerator> logger) : IAiTextGenerator
{
    private const string DefaultModel = "gemini-2.5-flash";
    public const string ApiKeyHeader = "x-goog-api-key";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);
    private readonly AiOptions _options = options.Value;

    public bool IsEnabled => true;

    public async Task<string?> GenerateAsync(
        string systemPrompt,
        IReadOnlyList<AiChatTurn> turns,
        CancellationToken cancellationToken = default)
    {
        if (turns.Count == 0 || !turns[^1].IsUser)
            return null;

        var apiKey = string.IsNullOrWhiteSpace(_options.ApiKey)
            ? Environment.GetEnvironmentVariable("GEMINI_API_KEY")
            : _options.ApiKey.Trim();

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            logger.LogWarning("Gemini API key is not configured; using rule-based answer.");
            return null;
        }

        var model = string.IsNullOrWhiteSpace(_options.Model) || _options.Model.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
            ? DefaultModel
            : _options.Model.Trim();

        // API key đi qua header x-goog-api-key, KHÔNG đặt trong query string: HttpClient log URL ở mức Information.
        var url = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

        var payload = new
        {
            system_instruction = new
            {
                parts = new[] { new { text = systemPrompt } }
            },
            contents = turns.Select(t => new
            {
                role = t.IsUser ? "user" : "model",
                parts = new[] { new { text = t.Text } }
            }).ToArray(),
            generationConfig = BuildGenerationConfig(model, _options.MaxOutputTokens)
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));

        try
        {
            var response = await SendAsync(url, apiKey, payload, timeout.Token);
            if (IsTransient(response.StatusCode))
            {
                // Free tier hay trả 429/503 thoáng qua: thử lại đúng 1 lần, vẫn trong hạn mức TimeoutSeconds.
                logger.LogInformation("Gemini returned HTTP {StatusCode}; retrying once.", (int)response.StatusCode);
                response.Dispose();
                await Task.Delay(RetryDelay, timeout.Token);
                response = await SendAsync(url, apiKey, payload, timeout.Token);
            }

            using var _ = response;
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Gemini returned HTTP {StatusCode} for model {Model}; using rule-based answer.", (int)response.StatusCode, model);
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);

            if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0)
                return null;

            var first = candidates[0];
            if (!first.TryGetProperty("content", out var content) ||
                !content.TryGetProperty("parts", out var parts) ||
                parts.GetArrayLength() == 0)
                return null;

            var texts = new List<string>();
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("text", out var textEl))
                {
                    var piece = textEl.GetString();
                    if (!string.IsNullOrWhiteSpace(piece))
                        texts.Add(piece.Trim());
                }
            }

            var result = string.Join("\n", texts).Trim();
            return result.Length == 0 ? null : result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Gemini call timed out after {Seconds}s; using rule-based answer.", _options.TimeoutSeconds);
            return null;
        }
        catch (Exception ex)
        {
            logger.LogWarning("Gemini call failed ({ExceptionType}); using rule-based answer.", ex.GetType().Name);
            return null;
        }
    }

    private Task<HttpResponseMessage> SendAsync(string url, string apiKey, object payload, CancellationToken cancellationToken)
    {
        // HttpRequestMessage không gửi lại được nên mỗi lần thử tạo request mới.
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Add(ApiKeyHeader, apiKey);
        return httpClient.SendAsync(request, cancellationToken);
    }

    private static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;

    /// <summary>
    /// gemini-2.5-flash bật "thinking" mặc định và token suy nghĩ bị tính chung vào maxOutputTokens (<= 1024 ở đây),
    /// dễ hết hạn mức trước khi có câu trả lời => phản hồi rỗng => fallback ngầm. Chatbot/so sánh phòng không cần
    /// suy luận dài nên tắt thinking (thinkingBudget = 0) cho dòng flash; dòng pro không cho tắt nên giữ nguyên.
    /// </summary>
    private static Dictionary<string, object> BuildGenerationConfig(string model, int maxOutputTokens)
    {
        var config = new Dictionary<string, object>
        {
            ["maxOutputTokens"] = Math.Min(1024, Math.Max(128, maxOutputTokens)),
            ["temperature"] = 0.4
        };

        if (model.StartsWith("gemini-2.5-flash", StringComparison.OrdinalIgnoreCase))
        {
            config["thinkingConfig"] = new Dictionary<string, object> { ["thinkingBudget"] = 0 };
        }

        return config;
    }
}
