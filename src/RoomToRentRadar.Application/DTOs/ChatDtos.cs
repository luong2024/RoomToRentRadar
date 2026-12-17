namespace RoomToRentRadar.Application.DTOs;

public sealed record CreateConversationRequest(string RoomId);

public sealed record SendMessageRequest(string ClientMessageId, string Content);

public sealed record MarkConversationAsReadRequest(long LastReadSequence);

public sealed record ConversationResponse(
    string Id,
    string RoomId,
    Guid TenantId,
    Guid LandlordId,
    string? LastMessageId,
    string? LastMessageContent,
    DateTimeOffset? LastMessageAt,
    long LastSequence,
    long TenantLastReadSequence,
    long LandlordLastReadSequence,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ConversationSummaryResponse(
    string Id,
    string RoomId,
    Guid TenantId,
    Guid LandlordId,
    string? LastMessageContent,
    DateTimeOffset? LastMessageAt,
    long LastSequence,
    int UnreadCount,
    DateTimeOffset UpdatedAt);

public sealed record PagedConversationsResponse(
    IReadOnlyList<ConversationSummaryResponse> Items,
    bool HasMore,
    DateTimeOffset? NextBeforeUpdatedAt,
    string? NextBeforeId);

public sealed record MessageResponse(
    string Id,
    string ConversationId,
    Guid SenderId,
    string Content,
    long Sequence,
    DateTimeOffset SentAt,
    string? ClientMessageId = null);

public sealed record PagedMessagesResponse(
    IReadOnlyList<MessageResponse> Items,
    bool HasMore,
    long? NextBeforeSequence);

public sealed record UnreadCountResponse(int Count);
