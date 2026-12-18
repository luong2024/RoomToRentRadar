using System.Text.Json;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Assistant;

namespace RoomToRentRadar.Application.Assistant;

public static class AiPendingActionMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static AssistantPendingActionDto ToDto(AssistantPendingAction action, DateTimeOffset nowUtc)
    {
        var effectiveStatus = action.Status == AssistantPendingActionStatus.Pending &&
                              nowUtc.ToUniversalTime() > action.ExpiresAtUtc
            ? AssistantPendingActionStatus.Expired
            : action.Status;

        IReadOnlyList<AssistantChangePreviewDto> changes;
        try
        {
            changes = JsonSerializer.Deserialize<List<AssistantChangePreviewDto>>(action.ChangesJson, JsonOptions)
                ?? [];
        }
        catch (JsonException)
        {
            changes = [];
        }

        return new AssistantPendingActionDto(
            action.Id,
            action.ToolName,
            action.PreviewTitle,
            action.PreviewSummary,
            changes,
            effectiveStatus,
            action.ExpiresAtUtc);
    }

    public static string SerializeChanges(IReadOnlyList<AssistantChangePreviewDto> changes) =>
        JsonSerializer.Serialize(changes, JsonOptions);

    public static string? SerializeClientActions(IReadOnlyList<AssistantClientActionDto> actions) =>
        actions.Count == 0 ? null : JsonSerializer.Serialize(actions, JsonOptions);

    public static IReadOnlyList<AssistantClientActionDto> DeserializeClientActions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Array.Empty<AssistantClientActionDto>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<AssistantClientActionDto>>(json, JsonOptions)
                ?? [];
        }
        catch (JsonException)
        {
            return Array.Empty<AssistantClientActionDto>();
        }
    }
}
