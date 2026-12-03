namespace RoomToRentRadar.Shared.Chat;

public static class ChatRules
{
    public const int MaxMessageLength = 1000;
    public const int MaxHandoffReasonLength = 300;
    public const int DefaultPageSize = 30;
    public const int MaxPageSize = 100;
    public const string HubPath = "/hubs/chat";
    public const string MessageReceivedEvent = "MessageReceived";
    public const string ConversationUpdatedEvent = "ConversationUpdated";
}
