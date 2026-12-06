using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RoomToRentRadar.Api.Authorization;

namespace RoomToRentRadar.Api.Hubs;

/// <summary>
/// SignalR hub at <c>/hubs/chat</c> (ADR-009, US14 AC2/AC3, <c>openapi.yaml</c> <c>x-signalr</c>).
/// Server-to-client only; messages are sent via REST <c>POST /api/conversations/{id}/messages</c>.
/// </summary>
[Authorize]
public sealed class ChatHub : Hub
{
    private readonly ChatConnectionTracker _tracker;

    public ChatHub(ChatConnectionTracker tracker)
    {
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
    }

    public static string UserGroupName(string userId) => $"user:{userId}";

    public override async Task OnConnectedAsync()
    {
        var userId = Context.User.GetRequiredUserId();
        _tracker.AddConnection(userId, Context.ConnectionId);
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroupName(userId));
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (Context.User.IsAuthenticatedUser())
        {
            var userId = Context.User.GetRequiredUserId();
            _tracker.RemoveConnection(userId, Context.ConnectionId);
        }

        await base.OnDisconnectedAsync(exception);
    }
}
