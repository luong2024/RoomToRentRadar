using Microsoft.Extensions.Options;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Models.Chat;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.UseCases.Chat;

public sealed class ListingChatAiOrchestrator(
    IChatRepository chatRepository,
    IListingChatAiResponder aiResponder,
    IOptions<ChatAiOptions> aiOptionsAccessor) : IListingChatAiOrchestrator
{
    public bool ShouldTriggerAi(ChatConversation conversation, bool isLandlord, string trimmedContent)
    {
        if (isLandlord)
        {
            return false;
        }

        var mentionsAi = trimmedContent.Contains("@ai", StringComparison.OrdinalIgnoreCase);
        return conversation.Status is ChatConversationStatus.AiActive or ChatConversationStatus.HandoffPending
            || mentionsAi;
    }

    public async Task<ChatMessage?> TryGenerateReplyAsync(
        ChatConversation conversation,
        string trimmedUserMessage,
        DateTime userMessageTimestamp,
        CancellationToken cancellationToken)
    {
        var listing = await chatRepository.GetListingForChatAsync(conversation.ListingId, cancellationToken);
        if (listing is null)
        {
            return null;
        }

        var historyLimit = Math.Clamp(aiOptionsAccessor.Value.HistoryMessageLimit, 1, 50);
        var recentMessages = await chatRepository.GetRecentMessagesAsync(
            conversation.Id,
            historyLimit,
            cancellationToken);

        var context = ChatDtoMapper.BuildAiContext(listing, recentMessages);
        var aiReply = await aiResponder.GenerateReplyAsync(context, trimmedUserMessage, cancellationToken);

        var aiTimestamp = DateTime.UtcNow;
        if (aiTimestamp <= userMessageTimestamp)
        {
            aiTimestamp = userMessageTimestamp.AddMilliseconds(1);
        }

        var safeContent = ChatTextSanitizer.NormalizeMessageContent(
            aiReply.Content,
            ChatTextSanitizer.DefaultAiReplyFallback);

        var aiReplyEntity = new ChatMessage
        {
            Id = Guid.NewGuid(),
            ConversationId = conversation.Id,
            SenderRole = ChatSenderRole.AiAssistant,
            SenderUserId = null,
            SenderName = ChatTextSanitizer.AiDisplayName,
            Content = safeContent,
            SuggestedHandoff = aiReply.SuggestHandoff,
            CreatedAt = aiTimestamp
        };

        chatRepository.AddMessage(aiReplyEntity);
        conversation.LastMessageAt = aiTimestamp;
        conversation.UpdatedAt = aiTimestamp;

        if (aiReply.SuggestHandoff && conversation.Status == ChatConversationStatus.AiActive)
        {
            conversation.Status = ChatConversationStatus.HandoffPending;
            conversation.HandoffRequestedAt ??= aiTimestamp;
            conversation.HandoffReason ??= ChatTextSanitizer.NormalizeHandoffReason(
                aiReply.HandoffReason,
                ChatTextSanitizer.DefaultAiHandoffReason);
        }

        return aiReplyEntity;
    }
}
