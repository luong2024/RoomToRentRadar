namespace RoomToRentRadar.Models.Chat;

/// <summary>
/// Delivery state for an outbound message displayed in the chat timeline.
/// </summary>
public enum ChatMessageDeliveryStatus
{
    Sent = 0,
    Sending = 1,
    Failed = 2
}

/// <summary>
/// Detailed representation of a room conversation between a tenant and landlord.
/// </summary>
public sealed record ConversationDetailModel(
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

/// <summary>
/// Summary representation shown in the conversations inbox list.
/// </summary>
public sealed record ConversationSummaryModel(
    string Id,
    string RoomId,
    Guid TenantId,
    Guid LandlordId,
    string? LastMessageContent,
    DateTimeOffset? LastMessageAt,
    long LastSequence,
    int UnreadCount,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Cursor-paginated response of conversations.
/// </summary>
public sealed record PagedConversationsResult(
    IReadOnlyList<ConversationSummaryModel> Items,
    bool HasMore,
    DateTimeOffset? NextBeforeUpdatedAt,
    string? NextBeforeId);

/// <summary>
/// Single persisted or optimistic message in a conversation.
/// </summary>
public sealed record ChatMessageModel(
    string Id,
    string ConversationId,
    Guid SenderId,
    string Content,
    long Sequence,
    DateTimeOffset SentAt,
    string? ClientMessageId = null,
    ChatMessageDeliveryStatus DeliveryStatus = ChatMessageDeliveryStatus.Sent);

/// <summary>
/// Cursor-paginated response of messages ordered newest-first from the API.
/// </summary>
public sealed record PagedMessagesResult(
    IReadOnlyList<ChatMessageModel> Items,
    bool HasMore,
    long? NextBeforeSequence);

/// <summary>
/// Enriched display metadata resolved from room details for UI presentation.
/// </summary>
public sealed record ConversationRoomMetadata(
    string RoomId,
    string RoomTitle,
    string? ThumbnailUrl,
    string? LandlordName,
    string? PriceText);

/// <summary>
/// Uniform result envelope returned by chat service operations.
/// </summary>
public sealed record ChatResult<T>(
    bool IsSuccess,
    T? Data = default,
    string? ErrorMessage = null,
    bool IsUnauthorized = false,
    bool IsForbidden = false,
    bool IsNotFound = false,
    bool IsConflict = false,
    bool IsValidationError = false,
    bool IsRateLimited = false)
{
    public static ChatResult<T> Success(T data) => new(true, Data: data);

    public static ChatResult<T> Failure(
        string errorMessage,
        bool isUnauthorized = false,
        bool isForbidden = false,
        bool isNotFound = false,
        bool isConflict = false,
        bool isValidationError = false,
        bool isRateLimited = false) =>
        new(
            false,
            ErrorMessage: errorMessage,
            IsUnauthorized: isUnauthorized,
            IsForbidden: isForbidden,
            IsNotFound: isNotFound,
            IsConflict: isConflict,
            IsValidationError: isValidationError,
            IsRateLimited: isRateLimited);
}
