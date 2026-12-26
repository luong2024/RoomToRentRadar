using System.Net.WebSockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadar.Services.Chat.Core;

public sealed class ChatRealtimeCoordinator : IChatRealtimeCoordinator, IDisposable
{
    private static readonly TimeSpan[] RetrySchedule =
    [
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)
    ];

    private readonly IChatRealtimeConnection _connection;
    private readonly IAppSession _session;
    private readonly ISessionStore _sessionStore;
    private readonly IChatGateway _gateway;
    private readonly IChatUnreadState _unread;
    private readonly IUiDispatcher _dispatcher;
    private readonly IDelayProvider _delay;
    private readonly ILogger<ChatRealtimeCoordinator> _logger;
    private readonly SemaphoreSlim _reconcileLock = new(1, 1);

    private volatile string? _myUserId;
    private volatile bool _foreground = true;
    private ChatConnectionState _lastState = ChatConnectionState.Disconnected;
    private CancellationTokenSource? _retryCts;
    private int _disposed;

    public ChatRealtimeCoordinator(
        IChatRealtimeConnection connection,
        IAppSession session,
        ISessionStore sessionStore,
        IChatGateway gateway,
        IChatUnreadState unread,
        IUiDispatcher dispatcher,
        IDelayProvider delay,
        ILogger<ChatRealtimeCoordinator>? logger = null)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _unread = unread ?? throw new ArgumentNullException(nameof(unread));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _delay = delay ?? throw new ArgumentNullException(nameof(delay));
        _logger = logger ?? NullLogger<ChatRealtimeCoordinator>.Instance;

        _connection.MessageReceived += OnHubMessage;
        _connection.ConversationRead += OnHubRead;
        _connection.StateChanged += OnHubState;
        _session.RoleChanged += OnSessionChanged;
        _session.SessionEnded += OnSessionChanged;
    }

    public event EventHandler<ChatMessageEvent>? MessageReceived;

    public event EventHandler<ConversationReadEvent>? ConversationRead;

    public event EventHandler? Reconnected;

    public ChatConnectionState ConnectionState => _connection.State;

    public string? ActiveConversationId { get; set; }

    public async Task<string?> GetCurrentUserIdAsync(CancellationToken ct = default)
    {
        if (_session.CurrentRole is null)
        {
            return null;
        }

        if (_myUserId is { } cached)
        {
            return cached;
        }

        var profile = await _sessionStore.GetCachedUserProfileAsync(ct);
        _myUserId = profile?.Id;
        return _myUserId;
    }

    public void Start() =>
        _ = ChatBackgroundTask.ObserveAsync(ReconcileAsync(), _logger, nameof(ReconcileAsync));

    public void SetForeground(bool isForeground)
    {
        _foreground = isForeground;
        Start();
    }

    public async Task RefreshUnreadAsync(CancellationToken ct = default)
    {
        if (_session.CurrentRole is null)
        {
            return;
        }

        try
        {
            var page = await _gateway.ListMyConversationsAsync(1, 50, ct);
            _unread.SetAll(page.Items.Select(c => new KeyValuePair<string, int>(c.Id, c.UnreadCount)));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (IsExpectedGatewayError(ex))
        {
            _logger.LogWarning(ex, "Failed to refresh unread chat conversation counts.");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _connection.MessageReceived -= OnHubMessage;
        _connection.ConversationRead -= OnHubRead;
        _connection.StateChanged -= OnHubState;
        _session.RoleChanged -= OnSessionChanged;
        _session.SessionEnded -= OnSessionChanged;
        CancelRetry();
        _reconcileLock.Dispose();
    }

    internal async Task ReconcileAsync()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            await _reconcileLock.WaitAsync();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            var signedIn = _session.CurrentRole is not null;
            if (!signedIn)
            {
                CancelRetry();
                _myUserId = null;
                ActiveConversationId = null;
                _unread.Clear();
            }
            else if (_myUserId is null)
            {
                _myUserId = (await _sessionStore.GetCachedUserProfileAsync())?.Id;
            }

            var wanted = signedIn && _foreground && _myUserId is not null;
            if (wanted)
            {
                if (_connection.State == ChatConnectionState.Disconnected)
                {
                    await TryStartAsync();
                }
            }
            else
            {
                CancelRetry();
                if (_connection.State != ChatConnectionState.Disconnected)
                {
                    await _connection.StopAsync();
                }
            }
        }
        catch (Exception ex) when (IsExpectedConnectionError(ex))
        {
            _logger.LogWarning(ex, "Failed to reconcile chat realtime connection.");
        }
        finally
        {
            _reconcileLock.Release();
        }
    }

    private async Task TryStartAsync()
    {
        try
        {
            await _connection.StartAsync();
            CancelRetry();
        }
        catch (Exception ex) when (IsExpectedConnectionError(ex))
        {
            _logger.LogWarning(ex, "Failed to start chat realtime connection; scheduling retry.");
            ScheduleRetry();
        }
    }

    private void ScheduleRetry()
    {
        CancelRetry();
        var cts = new CancellationTokenSource();
        _retryCts = cts;
        _ = ChatBackgroundTask.ObserveAsync(RetryLoopAsync(cts.Token), _logger, nameof(RetryLoopAsync));
    }

    private async Task RetryLoopAsync(CancellationToken ct)
    {
        for (var attempt = 0; !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                await _delay.DelayAsync(RetrySchedule[Math.Min(attempt, RetrySchedule.Length - 1)], ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var wanted = _session.CurrentRole is not null && _foreground && _myUserId is not null;
            if (!wanted || ct.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await _connection.StartAsync(ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (IsExpectedConnectionError(ex))
            {
                _logger.LogWarning(ex, "Chat realtime reconnect attempt {Attempt} failed.", attempt + 1);
            }
        }
    }

    private void CancelRetry()
    {
        var cts = Interlocked.Exchange(ref _retryCts, null);
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e) => Start();

    private void OnHubMessage(object? sender, MessageDto message)
    {
        var mine = string.Equals(message.SenderId, _myUserId, StringComparison.Ordinal);
        if (!mine && !string.Equals(message.ConversationId, ActiveConversationId, StringComparison.Ordinal))
        {
            _unread.Increment(message.ConversationId);
        }

        var evt = new ChatMessageEvent(message, mine);
        _dispatcher.Post(() => MessageReceived?.Invoke(this, evt));
    }

    private void OnHubRead(object? sender, ConversationReadEvent e) =>
        _dispatcher.Post(() => ConversationRead?.Invoke(this, e));

    private void OnHubState(object? sender, ChatConnectionState state)
    {
        var previous = _lastState;
        _lastState = state;
        if (state != ChatConnectionState.Connected)
        {
            return;
        }

        _ = ChatBackgroundTask.ObserveAsync(RefreshUnreadAsync(), _logger, nameof(RefreshUnreadAsync));
        if (previous == ChatConnectionState.Reconnecting)
        {
            _dispatcher.Post(() => Reconnected?.Invoke(this, EventArgs.Empty));
        }
    }

    private static bool IsExpectedGatewayError(Exception ex) =>
        ex is ApiException or HttpRequestException or OperationCanceledException;

    private static bool IsExpectedConnectionError(Exception ex) =>
        ex is ApiException
            or HttpRequestException
            or OperationCanceledException
            or IOException
            or TimeoutException
            or WebSocketException
            or InvalidOperationException;
}
