namespace RoomToRentRadar.Infrastructure.Adapters.Ai;

/// <summary>
/// Configuration for the Role-Aware AI Assistant (US17, ADR-015, BR-AI-05, BR-AI-06).
/// Supports <c>Mock</c> (Development/tests only), <c>Gemini</c>, and future local <c>OpenAiCompatible</c> (e.g. Qwen).
/// </summary>
public sealed class AiAssistantSettings
{
    public const string SectionName = "AiAssistant";

    public const string MockProvider = "Mock";
    public const string GeminiProvider = "Gemini";
    public const string OpenAiCompatibleProvider = "OpenAiCompatible";

    public string Provider { get; set; } = GeminiProvider;
    public string Model { get; set; } = "gemini-2.5-flash";
    public string BaseUrl { get; set; } = "https://generativelanguage.googleapis.com/v1beta";
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 15;
    public double Temperature { get; set; } = 0.2;
    public int MaxToolRounds { get; set; } = 3;
    public int MaxMessageLength { get; set; } = 1000;
    public int MaxHistoryMessages { get; set; } = 10;
    public int PendingActionTtlMinutes { get; set; } = 5;

    public bool IsMockProvider =>
        string.Equals(Provider?.Trim(), MockProvider, StringComparison.OrdinalIgnoreCase);

    /// <summary>BR-AI-05 / GUARDRAILS §1.5: Fail fast if Mock provider is enabled outside Development.</summary>
    public void ValidateForEnvironment(bool isDevelopment)
    {
        if (IsMockProvider && !isDevelopment)
        {
            throw new InvalidOperationException(
                "CRITICAL: Mock AI assistant provider is strictly prohibited outside the Development environment.");
        }

        if (TimeoutSeconds <= 0)
        {
            throw new InvalidOperationException("AiAssistant:TimeoutSeconds must be positive.");
        }

        if (MaxToolRounds is < 1 or > 5)
        {
            throw new InvalidOperationException("AiAssistant:MaxToolRounds must be between 1 and 5.");
        }

        if (PendingActionTtlMinutes is < 1 or > 60)
        {
            throw new InvalidOperationException("AiAssistant:PendingActionTtlMinutes must be between 1 and 60.");
        }
    }
}
