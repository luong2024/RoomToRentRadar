using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Chat;

internal static class ChatConversationAccess
{
    public static async Task<Conversation> GetForParticipantAsync(
        IConversationRepository conversationRepository,
        Guid userId,
        string conversationId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
        {
            throw new RequestValidationException("userId", "User identifier is required.");
        }

        var conversation = await conversationRepository.GetByIdAsync(conversationId, cancellationToken)
            ?? throw new NotFoundException("Conversation was not found.");
        if (!conversation.IsParticipant(userId))
        {
            throw new ConversationAccessDeniedException("You cannot access this conversation.");
        }

        return conversation;
    }
}
