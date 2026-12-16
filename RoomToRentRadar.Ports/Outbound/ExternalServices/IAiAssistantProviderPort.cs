namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

/// <summary>
/// Provider-agnostic LLM port supporting tool-calling (ADR-015, US17).
/// Implemented by <c>MockAiAssistantProviderAdapter</c> (Development/tests),
/// <c>GeminiAiAssistantProviderAdapter</c> (T17.2), and future local models (e.g. Qwen via OpenAI-compatible API).
/// </summary>
public interface IAiAssistantProviderPort
{
    Task<AiProviderResponse> GenerateTurnAsync(
        AiProviderRequest request,
        CancellationToken ct = default);
}

/// <summary>Normalized LLM turn request independent of Gemini/OpenAI/Qwen wire formats.</summary>
public sealed record AiProviderRequest(
    string SystemPrompt,
    IReadOnlyList<AiProviderMessage> Messages,
    IReadOnlyList<AiToolDefinition> Tools,
    double Temperature = 0.2);

/// <summary>Role of a message inside the LLM orchestration window.</summary>
public enum AiProviderMessageRole
{
    User = 1,
    Assistant = 2,
    Tool = 3
}

/// <summary>Single turn or tool-result message passed to the LLM provider.</summary>
public sealed record AiProviderMessage(
    AiProviderMessageRole Role,
    string Content,
    string? ToolName = null,
    string? ToolCallId = null);

/// <summary>Flat JSON-schema parameter descriptor optimized for both Gemini and smaller local models (Qwen 7B/14B).</summary>
public sealed record AiToolParameterDefinition(
    string Name,
    string Type,
    string Description,
    bool Required = false,
    IReadOnlyList<string>? EnumValues = null,
    string? ItemType = null);

/// <summary>Tool declaration exposed to the LLM after role-based RBAC filtering (BR-AI-01).</summary>
public sealed record AiToolDefinition(
    string Name,
    string Description,
    IReadOnlyList<AiToolParameterDefinition> Parameters);

/// <summary>Tool invocation requested by the LLM.</summary>
public sealed record AiToolCallRequest(
    string CallId,
    string ToolName,
    string ArgumentsJson);

/// <summary>Normalized LLM output: either a final text reply, one or more tool calls, or both.</summary>
public sealed record AiProviderResponse(
    string? Text,
    IReadOnlyList<AiToolCallRequest> ToolCalls)
{
    public bool HasToolCalls => ToolCalls.Count > 0;
}
