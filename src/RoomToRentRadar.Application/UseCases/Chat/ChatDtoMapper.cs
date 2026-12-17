using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.UseCases.Chat;

internal static class ChatDtoMapper
{
    public static ConversationResponse ToResponse(Conversation conversation, Guid userId)
    {
        var showPreview = conversation.GetDeletedThrough(userId) is not long deletedThrough ||
            conversation.LastSequence > deletedThrough;
        return new(
            conversation.Id,
            conversation.RoomId,
            conversation.TenantId,
            conversation.LandlordId,
            showPreview ? conversation.LastMessageId : null,
            showPreview ? conversation.LastMessageContent : null,
            showPreview ? conversation.LastMessageAt : null,
            conversation.LastSequence,
            conversation.TenantLastReadSequence,
            conversation.LandlordLastReadSequence,
            conversation.CreatedAt,
            conversation.UpdatedAt);
    }

    public static ConversationSummaryResponse ToSummary(Conversation conversation, int unreadCount) => new(
        conversation.Id,
        conversation.RoomId,
        conversation.TenantId,
        conversation.LandlordId,
        conversation.LastMessageContent,
        conversation.LastMessageAt,
        conversation.LastSequence,
        unreadCount,
        conversation.UpdatedAt);

    public static MessageResponse ToResponse(Message message) => new(
        message.Id,
        message.ConversationId,
        message.SenderId,
        message.Content,
        message.Sequence,
        message.SentAt,
        message.ClientMessageId);
}
