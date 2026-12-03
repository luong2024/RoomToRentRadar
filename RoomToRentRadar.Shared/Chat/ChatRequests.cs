namespace RoomToRentRadar.Shared.Chat;

public sealed record SendChatMessageRequest(string Content);

public sealed record RequestHandoffRequest(string? Reason = null);

public sealed record SendChatMessageResponse(
    ChatConversationDto Conversation,
    ChatMessageDto UserMessage,
    ChatMessageDto? AiReply);
