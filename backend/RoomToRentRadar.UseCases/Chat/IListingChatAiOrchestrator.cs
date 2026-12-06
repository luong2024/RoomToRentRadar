using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.UseCases.Chat;

public interface IListingChatAiOrchestrator
{
    bool ShouldTriggerAi(ChatConversation conversation, bool isLandlord, string trimmedContent);

    Task<ChatMessage?> TryGenerateReplyAsync(
        ChatConversation conversation,
        string trimmedUserMessage,
        DateTime userMessageTimestamp,
        CancellationToken cancellationToken);
}
