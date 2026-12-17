namespace RoomToRentRadar.Ports.Outbound.ExternalServices;

public interface IAiAssistantProviderPort
{
    Task<AiProviderResponse> GenerateTurnAsync(
        AiProviderRequest request,
        CancellationToken ct = default);
}

public sealed record AiProviderRequest(
    string SystemPrompt,
    IReadOnlyList<AiProviderMessage> Messages,
    IReadOnlyList<AiToolDefinition> Tools,
    double Temperature = 0.2);

public enum AiProviderMessageRole
{
    User = 1,
    Assistant = 2,
    Tool = 3
}

public sealed record AiProviderMessage(
    AiProviderMessageRole Role,
    string Content,
    string? ToolName = null,
    string? ToolCallId = null,
    IReadOnlyList<AiToolCallRequest>? ToolCalls = null);

public sealed record AiToolParameterDefinition(
    string Name,
    string Type,
    string Description,
    bool Required = false,
    IReadOnlyList<string>? EnumValues = null,
    string? ItemType = null);

public sealed record AiToolDefinition(
    string Name,
    string Description,
    IReadOnlyList<AiToolParameterDefinition> Parameters);

public sealed record AiToolCallRequest(
    string CallId,
    string ToolName,
    string ArgumentsJson);

public sealed record AiProviderResponse(
    string? Text,
    IReadOnlyList<AiToolCallRequest> ToolCalls)
{
    public bool HasToolCalls => ToolCalls.Count > 0;
}
