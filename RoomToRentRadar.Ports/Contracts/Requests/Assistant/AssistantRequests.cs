using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Requests.Assistant;

public sealed record AssistantHistoryTurnDto(
    AssistantMessageSender Sender,
    string Content);

public sealed record SendAssistantMessageRequest(
    string Message,
    string? ConversationId = null,
    IReadOnlyList<AssistantHistoryTurnDto>? History = null,
    string Locale = "vi",
    string? CurrentRoute = null);

public sealed record SendAssistantMessageCommand(
    string? ActorUserId,
    AssistantEffectiveRole EffectiveRole,
    bool IsVerifiedLandlord,
    SendAssistantMessageRequest Request);

public sealed record ConfirmAssistantActionCommand(
    string ActionId,
    string ActorUserId,
    AssistantEffectiveRole EffectiveRole,
    bool IsVerifiedLandlord,
    string Locale = "vi");

public sealed record CancelAssistantActionCommand(
    string ActionId,
    string ActorUserId,
    AssistantEffectiveRole EffectiveRole,
    string Locale = "vi");

public sealed record ListAssistantConversationsQuery(
    string ActorUserId,
    int PageNumber = 1,
    int PageSize = 20);

public sealed record GetAssistantConversationMessagesQuery(
    string ActorUserId,
    string ConversationId,
    int PageNumber = 1,
    int PageSize = 50);
