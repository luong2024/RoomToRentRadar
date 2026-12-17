using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Application.UseCases.Chat;

public sealed class DeleteConversationUseCase(IConversationRepository conversations)
{
    public async Task ExecuteAsync(Guid userId, string conversationId, CancellationToken cancellationToken)
    {
        var conversation = await ChatConversationAccess.GetForParticipantAsync(conversations, userId, conversationId, cancellationToken);
        await conversations.DeleteForParticipantAsync(conversation.Id, userId, conversation.LastSequence, cancellationToken);
    }
}
