namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// Abstraction for foreground chat synchronization ticks (polling or push transport).
/// </summary>
public interface IChatRealtimeClient : IAsyncDisposable
{
    bool IsRunning { get; }

    event EventHandler? SyncTickReceived;

    Task StartAsync(TimeSpan? interval = null, CancellationToken cancellationToken = default);

    Task StopAsync();
}
