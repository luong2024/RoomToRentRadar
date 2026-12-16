using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Assistant;

/// <summary>Safe client UI action (navigation, filter pre-fill, or form draft) returned to MAUI (US17 AC2–AC4).</summary>
public sealed record AssistantClientActionDto(
    string Type,
    IReadOnlyDictionary<string, object?> Payload);

/// <summary>Single field-level diff shown inside an AI Confirmation Card (US17 AC5).</summary>
public sealed record AssistantChangePreviewDto(
    string Field,
    string? OldValue,
    string NewValue);

/// <summary>Pending mutating action preview awaiting explicit user Confirm/Cancel (US17 AC5, BR-AI-02).</summary>
public sealed record AssistantPendingActionDto(
    string ActionId,
    string ToolName,
    string Title,
    string Summary,
    IReadOnlyList<AssistantChangePreviewDto> Changes,
    AssistantPendingActionStatus Status,
    DateTimeOffset ExpiresAtUtc);

/// <summary>Response for <c>POST /api/assistant/messages</c> (UC-50).</summary>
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

/// <summary>Response for <c>POST /api/assistant/actions/{actionId}/confirm</c> and <c>/cancel</c> (UC-51).</summary>
public sealed record AssistantActionExecutionDto(
    string ActionId,
    AssistantPendingActionStatus Status,
    string Reply,
    IReadOnlyList<AssistantClientActionDto> ClientActions);

/// <summary>Summary row in <c>GET /api/assistant/conversations</c> (UC-52).</summary>
public sealed record AssistantConversationSummaryDto(
    string Id,
    string Title,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>Message item in <c>GET /api/assistant/conversations/{conversationId}/messages</c> (UC-52).</summary>
public sealed record AssistantMessageItemDto(
    string Id,
    AssistantMessageSender Sender,
    string Content,
    IReadOnlyList<AssistantClientActionDto> ClientActions,
    AssistantPendingActionDto? PendingAction,
    DateTimeOffset CreatedAtUtc);
