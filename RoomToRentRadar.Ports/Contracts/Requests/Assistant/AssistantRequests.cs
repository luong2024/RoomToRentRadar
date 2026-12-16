using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Assistant;

/// <summary>Stateless history turn supplied by Guest clients (BR-AI-06, docs/api/openapi.yaml).</summary>
public sealed record AssistantHistoryTurnDto(
    AssistantMessageSender Sender,
    string Content);

/// <summary>
/// Whitelisted HTTP request body for <c>POST /api/assistant/messages</c> (US17, UC-50).
/// Deliberately excludes Role, UserId, and IsVerified — those come exclusively from JWT claims (BR-AI-01).
/// </summary>
public sealed record SendAssistantMessageRequest(
    string Message,
    string? ConversationId = null,
    IReadOnlyList<AssistantHistoryTurnDto>? History = null,
    string Locale = "vi",
    string? CurrentRoute = null);

/// <summary>Server-side command wrapping the HTTP request with JWT-derived identity/role (BR-AI-01).</summary>
public sealed record SendAssistantMessageCommand(
    string? ActorUserId,
    AssistantEffectiveRole EffectiveRole,
    bool IsVerifiedLandlord,
    SendAssistantMessageRequest Request);

/// <summary>Command to confirm a pending mutating AI action (UC-51, BR-AI-02).</summary>
public sealed record ConfirmAssistantActionCommand(
    string ActionId,
    string ActorUserId,
    AssistantEffectiveRole EffectiveRole,
    bool IsVerifiedLandlord,
    string Locale = "vi");

/// <summary>Command to cancel a pending mutating AI action (UC-51, BR-AI-02).</summary>
public sealed record CancelAssistantActionCommand(
    string ActionId,
    string ActorUserId,
    string Locale = "vi");

/// <summary>Query for an authenticated user's AI conversation history (UC-52).</summary>
public sealed record ListAssistantConversationsQuery(
    string ActorUserId,
    int PageNumber = 1,
    int PageSize = 20);

/// <summary>Query for messages inside an authenticated user's AI conversation (UC-52).</summary>
public sealed record GetAssistantConversationMessagesQuery(
    string ActorUserId,
    string ConversationId,
    int PageNumber = 1,
    int PageSize = 50);
