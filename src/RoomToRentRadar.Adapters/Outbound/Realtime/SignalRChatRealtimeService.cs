using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Adapters.Inbound.WebApi.Hubs;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Outbound.Realtime;

/// <summary>
/// Delivers best-effort notifications only after the message/read state is durable.
/// A delivery failure is logged and never rolls back persisted chat data.
/// </summary>
public sealed class SignalRChatRealtimeService : IChatRealtimeService
{
    private readonly IHubContext<ChatHub> _hubContext;
    private readonly ILogger<SignalRChatRealtimeService> _logger;

    public SignalRChatRealtimeService(IHubContext<ChatHub> hubContext, ILogger<SignalRChatRealtimeService> logger)
    {
        _hubContext = hubContext ?? throw new ArgumentNullException(nameof(hubContext));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task NotifyConversationCreatedAsync(Guid tenantId, Guid landlordId, ConversationResponse conversation, CancellationToken cancellationToken = default)
    {
        try
        {
            await _hubContext.Clients.Users([tenantId.ToString("D"), landlordId.ToString("D")])
                .SendAsync("ConversationCreated", conversation, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Conversation {ConversationId} was persisted but could not be delivered in real time.", conversation.Id);
        }
    }

    public async Task NotifyMessageReceivedAsync(Guid tenantId, Guid landlordId, MessageResponse message, CancellationToken cancellationToken = default)
    {
        try
        {
            await _hubContext.Clients.Users([tenantId.ToString("D"), landlordId.ToString("D")])
                .SendAsync("MessageReceived", message, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Chat message {MessageId} was persisted but could not be delivered in real time.", message.Id);
        }
    }

    public async Task NotifyMessagesReadAsync(
        Guid tenantId,
        Guid landlordId,
        string conversationId,
        Guid readerId,
        long lastReadSequence,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _hubContext.Clients.Users([tenantId.ToString("D"), landlordId.ToString("D")])
                .SendAsync("MessagesRead", new
                {
                    ConversationId = conversationId,
                    ReaderId = readerId,
                    LastReadSequence = lastReadSequence
                }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Chat read receipt for conversation {ConversationId} was persisted but could not be delivered in real time.", conversationId);
        }
    }
}
