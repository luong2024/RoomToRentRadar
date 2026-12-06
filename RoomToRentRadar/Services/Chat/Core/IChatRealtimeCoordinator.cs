using RoomToRentRadar.Client.Adapters.Abstractions;

namespace RoomToRentRadar.Services.Chat.Core;

/// <summary>
/// Owns the single SignalR connection for the app (ADR-009): connected while the app is in the foreground
/// and the user is signed in; keeps the Messages tab badge up to date. Events are raised on the UI thread.
/// </summary>
public interface IChatRealtimeCoordinator
{
    event EventHandler<ChatMessageEvent>? MessageReceived;

    event EventHandler<ConversationReadEvent>? ConversationRead;

    /// <summary>Raised after an automatic reconnect so open screens can refetch what they missed.</summary>
    event EventHandler? Reconnected;

    ChatConnectionState ConnectionState { get; }

    /// <summary>Conversation currently on screen; its incoming messages do not count as unread.</summary>
    string? ActiveConversationId { get; set; }

    Task<string?> GetCurrentUserIdAsync(CancellationToken ct = default);

    /// <summary>Re-evaluates whether the connection should be up (sign-in/out, foreground).</summary>
    void Start();

    void SetForeground(bool isForeground);

    Task RefreshUnreadAsync(CancellationToken ct = default);
}
