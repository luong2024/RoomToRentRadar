using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Hubs;

/// <summary>
/// Authenticated connection endpoint for chat events. Message writes remain REST use cases.
/// </summary>
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
public sealed class ChatHub : Hub
{
}
