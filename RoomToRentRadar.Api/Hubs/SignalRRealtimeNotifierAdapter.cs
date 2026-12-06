using Microsoft.AspNetCore.SignalR;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Api.Hubs;

/// <summary>
/// SignalR implementation of <see cref="IRealtimeNotifierPort"/> targeting user groups <c>user:{userId}</c>
/// (ADR-009, <c>openapi.yaml</c> <c>x-signalr</c>).
/// </summary>
public sealed class SignalRRealtimeNotifierAdapter : IRealtimeNotifierPort
{
    private const string MessageReceivedMethod = "MessageReceived";
    private const string ConversationReadMethod = "ConversationRead";

    private readonly IHubContext<ChatHub> _hubContext;
    private readonly ChatConnectionTracker _connectionTracker;
    private readonly ILogger<SignalRRealtimeNotifierAdapter>? _logger;

    public SignalRRealtimeNotifierAdapter(
        IHubContext<ChatHub> hubContext,
        ChatConnectionTracker connectionTracker,
        ILogger<SignalRRealtimeNotifierAdapter>? logger = null)
    {
        _hubContext = hubContext ?? throw new ArgumentNullException(nameof(hubContext));
        _connectionTracker = connectionTracker ?? throw new ArgumentNullException(nameof(connectionTracker));
        _logger = logger;
    }

    public async Task<bool> NotifyMessageReceivedAsync(string recipientUserId, MessageDto message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (string.IsNullOrWhiteSpace(recipientUserId) || !_connectionTracker.HasActiveConnections(recipientUserId))
        {
            return false;
        }

        try
        {
            await _hubContext.Clients
                .Group(ChatHub.UserGroupName(recipientUserId))
                .SendAsync(MessageReceivedMethod, message, ct)
                .ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "SignalR MessageReceived dispatch failed for user {UserId}. Falling back to push.", recipientUserId);
            return false;
        }
    }

    public async Task NotifyConversationReadAsync(
        string otherUserId,
        string conversationId,
        string readerUserId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(otherUserId) || !_connectionTracker.HasActiveConnections(otherUserId))
        {
            return;
        }

        try
        {
            var payload = new ConversationReadPayload(conversationId, readerUserId, lastReadAtUtc);
            await _hubContext.Clients
                .Group(ChatHub.UserGroupName(otherUserId))
                .SendAsync(ConversationReadMethod, payload, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "SignalR ConversationRead dispatch failed for user {UserId}.", otherUserId);
        }
    }

    private sealed record ConversationReadPayload(string ConversationId, string UserId, DateTime LastReadAtUtc);
}
