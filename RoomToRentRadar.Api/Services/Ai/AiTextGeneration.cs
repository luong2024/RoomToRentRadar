namespace RoomToRentRadar.Api.Services.Ai;

/// <summary>Cấu hình section "Ai" trong appsettings.json (US14 T14.1, US15 T15.1).</summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";

    /// <summary>false (mặc định) = không gọi LLM, các API dùng câu trả lời sinh theo luật (deterministic).</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Nhà cung cấp LLM: "Claude" (mặc định) hoặc "Gemini" (Google AI Studio, US19 T19.1).
    /// Bật Gemini lúc chạy bằng biến môi trường, không sửa appsettings:
    /// <c>Ai__Enabled=true</c>, <c>Ai__Provider=Gemini</c>, <c>Ai__Model=gemini-2.5-flash</c>,
    /// <c>Ai__ApiKey=&lt;key&gt;</c> (hoặc <c>GEMINI_API_KEY</c>). Thiếu key/lỗi mạng => tự fallback trả lời theo luật.
    /// </summary>
    public string Provider { get; set; } = "Claude";

    public string Model { get; set; } = "claude-opus-5-5";

    /// <summary>
    /// Không đặt key trong appsettings.json hay source. Đặt qua biến môi trường <c>Ai__ApiKey</c>
    /// hoặc <c>dotnet user-secrets set "Ai:ApiKey" "..."</c> khi chạy local. Để trống thì Claude đọc
    /// ANTHROPIC_API_KEY, Gemini đọc GEMINI_API_KEY.
    /// </summary>
    public string? ApiKey { get; set; }

    /// <summary>Quá thời gian này thì bỏ LLM, trả câu trả lời theo luật để app không bị treo.</summary>
    public int TimeoutSeconds { get; set; } = 25;

    public int MaxOutputTokens { get; set; } = 4000;
}

/// <summary>Một lượt hội thoại gửi cho LLM. <see cref="IsUser"/> = false là lượt của trợ lý.</summary>
public sealed record AiChatTurn(bool IsUser, string Text);

/// <summary>
/// Cổng sinh văn bản bằng LLM, tách khỏi nghiệp vụ (DIP): service chỉ biết "có thể có câu trả lời AI hoặc không".
/// Trả <c>null</c> khi AI tắt, lỗi mạng, quá thời gian hoặc bị từ chối — nơi gọi phải tự fallback.
/// </summary>
public interface IAiTextGenerator
{
    bool IsEnabled { get; }

    Task<string?> GenerateAsync(
        string systemPrompt,
        IReadOnlyList<AiChatTurn> turns,
        CancellationToken cancellationToken = default);
}

/// <summary>Mặc định khi <c>Ai:Enabled = false</c>: không gọi mạng, luôn để service dùng câu trả lời theo luật.</summary>
public sealed class DisabledAiTextGenerator : IAiTextGenerator
{
    public bool IsEnabled => false;

    public Task<string?> GenerateAsync(
        string systemPrompt,
        IReadOnlyList<AiChatTurn> turns,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);
}
