using Microsoft.AspNetCore.SignalR;
using RoomToRentRadar.Ports.Outbound.Services;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadar.Api.Features.Chat;

public sealed class SignalRChatRealtimeNotifier(IHubContext<ChatHub> hubContext) : IChatRealtimeNotifier
{
    public Task NotifyMessageAsync(
        ChatConversationDto conversation,
        ChatMessageDto message,
        CancellationToken cancellationToken)
    {
        return hubContext.Clients
            .Group(ChatHub.ConversationGroup(conversation.Id))
            .SendAsync(ChatRules.MessageReceivedEvent, message, cancellationToken);
    }

    public async Task NotifyConversationUpdatedAsync(
        ChatConversationDto conversation,
        CancellationToken cancellationToken)
    {
        await hubContext.Clients
            .Group(ChatHub.ConversationGroup(conversation.Id))
            .SendAsync(ChatRules.ConversationUpdatedEvent, conversation, cancellationToken);

        await hubContext.Clients
            .Group(ChatHub.UserGroup(conversation.StudentId))
            .SendAsync(ChatRules.ConversationUpdatedEvent, conversation, cancellationToken);

        if (conversation.LandlordId.HasValue)
        {
            await hubContext.Clients
                .Group(ChatHub.UserGroup(conversation.LandlordId.Value))
                .SendAsync(ChatRules.ConversationUpdatedEvent, conversation, cancellationToken);
        }
    }
}
