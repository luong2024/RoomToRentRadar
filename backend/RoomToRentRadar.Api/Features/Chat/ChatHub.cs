using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RoomToRentRadar.Api.Features.Auth;
using RoomToRentRadar.Ports.Inbound;

namespace RoomToRentRadar.Api.Features.Chat;

[Authorize]
public sealed class ChatHub(IChatUseCase chatUseCase) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity?.IsAuthenticated == true)
        {
            var userId = Context.User.GetUserId();
            await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        }

        await base.OnConnectedAsync();
    }

    public async Task JoinConversationAsync(Guid conversationId)
    {
        if (Context.User?.Identity?.IsAuthenticated != true)
        {
            throw new HubException("Unauthorized.");
        }

        var userId = Context.User.GetUserId();
        var result = await chatUseCase.GetConversationAsync(
            conversationId,
            userId,
            Context.ConnectionAborted);

        if (!result.IsSuccess)
        {
            throw new HubException(result.Error?.Message ?? "Cannot join conversation.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));
    }

    public Task LeaveConversationAsync(Guid conversationId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, ConversationGroup(conversationId));

    public static string ConversationGroup(Guid conversationId) => $"conv:{conversationId:N}";
    public static string UserGroup(Guid userId) => $"user:{userId:N}";
}
