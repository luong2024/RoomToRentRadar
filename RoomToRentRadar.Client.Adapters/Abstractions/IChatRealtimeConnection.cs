using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Client.Adapters.Abstractions;

public enum ChatConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}

public sealed record ConversationReadEvent(
    string ConversationId,
    string UserId,
    DateTime LastReadAtUtc);

/// <summary>
/// Real-time chat receive channel over SignalR <c>/hubs/chat</c> (ADR-003, ADR-009, US14 AC2/AC3).
/// </summary>
public interface IChatRealtimeConnection : IAsyncDisposable
{
    ChatConnectionState State { get; }

    event EventHandler<MessageDto>? MessageReceived;

    event EventHandler<ConversationReadEvent>? ConversationRead;

    event EventHandler<ChatConnectionState>? StateChanged;

    Task StartAsync(CancellationToken ct = default);

    Task StopAsync(CancellationToken ct = default);
}
