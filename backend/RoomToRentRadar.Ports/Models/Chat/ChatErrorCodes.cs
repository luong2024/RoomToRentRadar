namespace RoomToRentRadar.Ports.Models.Chat;

public static class ChatErrorCodes
{
    public const string ListingNotFound = "listing_not_found";
    public const string ListingUnavailable = "listing_unavailable";
    public const string ConversationNotFound = "conversation_not_found";
    public const string ConversationForbidden = "conversation_forbidden";
    public const string CannotChatOwnListing = "cannot_chat_own_listing";
    public const string ConversationClosed = "conversation_closed";
    public const string InvalidMessage = "invalid_chat_message";
    public const string InvalidHandoffReason = "invalid_handoff_reason";
    public const string RateLimited = "chat_rate_limited";
}
