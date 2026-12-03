namespace RoomToRentRadar.Shared.Chat;

public sealed record ChatMessageDto(
    Guid Id,
    Guid ConversationId,
    ChatSenderRole SenderRole,
    Guid? SenderUserId,
    string SenderName,
    string Content,
    bool SuggestedHandoff,
    DateTime CreatedAt);
