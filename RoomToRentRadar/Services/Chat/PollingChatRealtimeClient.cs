namespace RoomToRentRadar.Services.Chat;

/// <summary>
/// A lightweight foreground synchronization source. REST stays authoritative;
/// the timer only tells interested screens when to refresh, so it can later be
/// replaced by a SignalR implementation without changing presentation code.
/// </summary>
public sealed class PollingChatRealtimeClient : IChatRealtimeClient
{
    private static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private CancellationTokenSource? _runCts;
    private Task? _runTask;
    private bool _disposed;

    public bool IsRunning => Volatile.Read(ref _runCts) is not null;

    public event EventHandler? SyncTickReceived;

    public async Task StartAsync(TimeSpan? interval = null, CancellationToken cancellationToken = default)
    {
        var effectiveInterval = interval ?? DefaultInterval;
        if (effectiveInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(interval), "The sync interval must be positive.");
        }

        await _lifecycleGate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_runCts is not null)
            {
                return;
            }

            var runCts = new CancellationTokenSource();
            _runCts = runCts;
            _runTask = RunAsync(effectiveInterval, runCts.Token);
        }
        finally
        {
            _lifecycleGate.Release();
        }

        RaiseSyncTick();
    }

    public async Task StopAsync()
    {
        Task? runningTask;
        CancellationTokenSource? runCts;
        await _lifecycleGate.WaitAsync();
        try
        {
            runCts = _runCts;
            runningTask = _runTask;
            _runCts = null;
            _runTask = null;
        }
        finally
        {
            _lifecycleGate.Release();
        }

        if (runCts is null)
        {
            return;
        }

        runCts.Cancel();
        try
        {
            if (runningTask is not null)
            {
                await runningTask;
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown of the foreground polling loop.
        }
        finally
        {
            runCts.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync();
        _lifecycleGate.Dispose();
    }

    private async Task RunAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(interval);
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            RaiseSyncTick();
        }
    }

    private void RaiseSyncTick()
    {
        var handlers = SyncTickReceived;
        if (handlers is null)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch
            {
                // A display refresh must not stop delivery to other chat screens.
            }
        }
    }
}
