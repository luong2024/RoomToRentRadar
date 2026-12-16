using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Assistant;

public sealed record AssistantClientActionDto(
    string Type,
    IReadOnlyDictionary<string, object?> Payload);

public sealed record AssistantChangePreviewDto(
    string Field,
    string? OldValue,
    string NewValue);

public sealed record AssistantPendingActionDto(
    string ActionId,
    string ToolName,
    string Title,
    string Summary,
    IReadOnlyList<AssistantChangePreviewDto> Changes,
    AssistantPendingActionStatus Status,
    DateTimeOffset ExpiresAtUtc);

public sealed record AssistantMessageResponseDto(
    string? ConversationId,
    string? MessageId,
    string Reply,
    AssistantEffectiveRole EffectiveRole,
    IReadOnlyList<AssistantClientActionDto> ClientActions,
    AssistantPendingActionDto? PendingAction,
    IReadOnlyList<string> QuickPrompts,
    bool IsFallback,
    DateTimeOffset CreatedAtUtc);

public sealed record AssistantActionExecutionDto(
    string ActionId,
    AssistantPendingActionStatus Status,
    string Reply,
    IReadOnlyList<AssistantClientActionDto> ClientActions);

public sealed record AssistantConversationSummaryDto(
    string Id,
    string Title,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record AssistantMessageItemDto(
    string Id,
    AssistantMessageSender Sender,
    string Content,
    IReadOnlyList<AssistantClientActionDto> ClientActions,
    AssistantPendingActionDto? PendingAction,
    DateTimeOffset CreatedAtUtc);
