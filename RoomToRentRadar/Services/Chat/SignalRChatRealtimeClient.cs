using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Chat;

internal interface IChatHubConnection : IAsyncDisposable
{
    HubConnectionState State { get; }
    event Func<string?, Task>? Reconnected;
    void OnMessageReceived(Action<ChatMessageDto> handler);
    void OnConversationUpdated(Action<ChatConversationDto> handler);
    Task StartAsync(CancellationToken cancellationToken = default);
    Task InvokeAsync(string methodName, Guid conversationId, CancellationToken cancellationToken = default);
}

public sealed class SignalRChatRealtimeClient : IChatRealtimeClient
{
    private readonly ITokenStore _tokenStore;
    private readonly Func<IChatHubConnection> _connectionFactory;
    private readonly Action<Action> _dispatchToMainThread;
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private readonly object _groupsGate = new();
    private readonly HashSet<Guid> _joinedConversations = [];
    private IChatHubConnection? _connection;

    public SignalRChatRealtimeClient(ITokenStore tokenStore)
        : this(
            tokenStore,
            () => CreateSignalRConnection(tokenStore),
            MainThread.BeginInvokeOnMainThread)
    {
    }

    internal SignalRChatRealtimeClient(
        ITokenStore tokenStore,
        Func<IChatHubConnection> connectionFactory,
        Action<Action> dispatchToMainThread)
    {
        _tokenStore = tokenStore;
        _connectionFactory = connectionFactory;
        _dispatchToMainThread = dispatchToMainThread;
    }

    public event Action<ChatMessageDto>? MessageReceived;
    public event Action<ChatConversationDto>? ConversationUpdated;
    public event Action? Reconnected;

    public async Task EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        await EnsureConnectedInternalAsync(cancellationToken);
    }

    public async Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        lock (_groupsGate)
        {
            _joinedConversations.Add(conversationId);
        }

        var (connection, startedNow) = await EnsureConnectedInternalAsync(cancellationToken);
        if (!startedNow && connection is { State: HubConnectionState.Connected })
        {
            await connection.InvokeAsync("JoinConversationAsync", conversationId, cancellationToken);
        }
    }

    public async Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        lock (_groupsGate)
        {
            _joinedConversations.Remove(conversationId);
        }

        var connection = _connection;
        if (connection is { State: HubConnectionState.Connected })
        {
            await connection.InvokeAsync("LeaveConversationAsync", conversationId, cancellationToken);
        }
    }

    public async Task DisconnectAsync()
    {
        lock (_groupsGate)
        {
            _joinedConversations.Clear();
        }

        await _connectionLock.WaitAsync();
        try
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_groupsGate)
        {
            _joinedConversations.Clear();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }

        _connectionLock.Dispose();
    }

    private async Task<(IChatHubConnection? Connection, bool StartedNow)> EnsureConnectedInternalAsync(
        CancellationToken cancellationToken)
    {
        var token = await _tokenStore.GetAccessTokenAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            return (null, false);
        }

        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is not null)
            {
                if (_connection.State == HubConnectionState.Disconnected)
                {
                    await _connection.StartAsync(cancellationToken);
                    await RejoinTrackedConversationsAsync(_connection, cancellationToken);
                    return (_connection, true);
                }

                return (_connection, false);
            }

            var connection = _connectionFactory();
            connection.OnMessageReceived(msg =>
            {
                _dispatchToMainThread(() => MessageReceived?.Invoke(msg));
            });

            connection.OnConversationUpdated(conv =>
            {
                _dispatchToMainThread(() => ConversationUpdated?.Invoke(conv));
            });

            connection.Reconnected += async _ =>
            {
                await RejoinTrackedConversationsAsync(connection, CancellationToken.None);
                _dispatchToMainThread(() => Reconnected?.Invoke());
            };

            await connection.StartAsync(cancellationToken);
            _connection = connection;
            await RejoinTrackedConversationsAsync(connection, cancellationToken);
            return (_connection, true);
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    private async Task RejoinTrackedConversationsAsync(
        IChatHubConnection connection,
        CancellationToken cancellationToken)
    {
        Guid[] snapshot;
        lock (_groupsGate)
        {
            if (_joinedConversations.Count == 0)
            {
                return;
            }

            snapshot = [.. _joinedConversations];
        }

        foreach (var conversationId in snapshot)
        {
            if (connection.State != HubConnectionState.Connected)
            {
                break;
            }

            try
            {
                await connection.InvokeAsync("JoinConversationAsync", conversationId, cancellationToken);
            }
            catch
            {
                // Best effort re-join per conversation so one closed/forbidden group does not block others.
            }
        }
    }

    private static IChatHubConnection CreateSignalRConnection(ITokenStore tokenStore)
    {
        var hubUrl = $"{ApiConstants.BaseAddress.TrimEnd('/')}{ChatRules.HubPath}";
        var connection = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.AccessTokenProvider = () => tokenStore.GetAccessTokenAsync();
            })
            .AddJsonProtocol(options =>
            {
                options.PayloadSerializerOptions = ApiJson.Options;
            })
            .WithAutomaticReconnect()
            .Build();

        return new SignalRHubConnectionAdapter(connection);
    }

    private sealed class SignalRHubConnectionAdapter(HubConnection inner) : IChatHubConnection
    {
        public HubConnectionState State => inner.State;

        public event Func<string?, Task>? Reconnected
        {
            add => inner.Reconnected += value;
            remove => inner.Reconnected -= value;
        }

        public void OnMessageReceived(Action<ChatMessageDto> handler) =>
            inner.On(ChatRules.MessageReceivedEvent, handler);

        public void OnConversationUpdated(Action<ChatConversationDto> handler) =>
            inner.On(ChatRules.ConversationUpdatedEvent, handler);

        public Task StartAsync(CancellationToken cancellationToken = default) =>
            inner.StartAsync(cancellationToken);

        public Task InvokeAsync(string methodName, Guid conversationId, CancellationToken cancellationToken = default) =>
            inner.InvokeAsync(methodName, conversationId, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
