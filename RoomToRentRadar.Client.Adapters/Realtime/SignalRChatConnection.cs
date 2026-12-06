using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;

namespace RoomToRentRadar.Client.Adapters.Realtime;

/// <summary>
/// SignalR client adapter connecting to <c>/hubs/chat</c> with automatic reconnect and JWT access token auth
/// (ADR-003, ADR-009, US14 AC2/AC3).
/// </summary>
public sealed class SignalRChatConnection : IChatRealtimeConnection, IDisposable
{
    private const string MessageReceivedMethod = "MessageReceived";
    private const string ConversationReadMethod = "ConversationRead";

    private readonly ApiOptions _options;
    private readonly ISessionStore _sessionStore;
    private readonly TokenRefreshCoordinator? _refreshCoordinator;
    private readonly Action<HttpConnectionOptions>? _configureConnection;
    private readonly ILogger<SignalRChatConnection>? _logger;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);

    private HubConnection? _hubConnection;
    private ChatConnectionState _state = ChatConnectionState.Disconnected;
    private bool _disposed;

    public SignalRChatConnection(
        ApiOptions options,
        ISessionStore sessionStore,
        TokenRefreshCoordinator? refreshCoordinator = null,
        ILogger<SignalRChatConnection>? logger = null)
        : this(options, sessionStore, refreshCoordinator, configureConnection: null, logger)
    {
    }

    internal SignalRChatConnection(
        ApiOptions options,
        ISessionStore sessionStore,
        TokenRefreshCoordinator? refreshCoordinator,
        Action<HttpConnectionOptions>? configureConnection,
        ILogger<SignalRChatConnection>? logger = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _sessionStore = sessionStore ?? throw new ArgumentNullException(nameof(sessionStore));
        _refreshCoordinator = refreshCoordinator;
        _configureConnection = configureConnection;
        _logger = logger;
    }

    public ChatConnectionState State
    {
        get => _state;
        private set
        {
            if (_state == value)
            {
                return;
            }

            _state = value;
            StateChanged?.Invoke(this, value);
        }
    }

    public event EventHandler<MessageDto>? MessageReceived;

    public event EventHandler<ConversationReadEvent>? ConversationRead;

    public event EventHandler<ChatConnectionState>? StateChanged;

    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (State is ChatConnectionState.Connected or ChatConnectionState.Connecting)
            {
                return;
            }

            var token = await ResolveAccessTokenAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(token))
            {
                State = ChatConnectionState.Disconnected;
                return;
            }

            State = ChatConnectionState.Connecting;
            var connection = BuildHubConnection();
            _hubConnection = connection;

            try
            {
                await connection.StartAsync(ct).ConfigureAwait(false);
                State = ChatConnectionState.Connected;
            }
            catch
            {
                _hubConnection = null;
                State = ChatConnectionState.Disconnected;
                await DisposeConnectionSafeAsync(connection).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_disposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = _hubConnection;
            _hubConnection = null;

            if (connection is not null)
            {
                try
                {
                    await connection.StopAsync(ct).ConfigureAwait(false);
                }
                finally
                {
                    await DisposeConnectionSafeAsync(connection).ConfigureAwait(false);
                }
            }

            State = ChatConnectionState.Disconnected;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var connection = Interlocked.Exchange(ref _hubConnection, null);
        State = ChatConnectionState.Disconnected;

        if (connection is not null)
        {
            _ = DisposeConnectionSafeAsync(connection);
        }

        _lifecycleLock.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var connection = Interlocked.Exchange(ref _hubConnection, null);
        State = ChatConnectionState.Disconnected;

        if (connection is not null)
        {
            await DisposeConnectionSafeAsync(connection).ConfigureAwait(false);
        }

        _lifecycleLock.Dispose();
    }

    private HubConnection BuildHubConnection()
    {
        var hubUri = new Uri(_options.BaseUrl, "/hubs/chat");
        var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, options =>
            {
                options.AccessTokenProvider = ResolveAccessTokenAsync;
                _configureConnection?.Invoke(options);
            })
            .WithAutomaticReconnect()
            .AddJsonProtocol(protocol =>
            {
                protocol.PayloadSerializerOptions.PropertyNameCaseInsensitive = true;
                protocol.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                protocol.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();

        connection.On<MessageDto>(MessageReceivedMethod, message =>
        {
            MessageReceived?.Invoke(this, message);
        });

        connection.On<ConversationReadEvent>(ConversationReadMethod, readEvent =>
        {
            ConversationRead?.Invoke(this, readEvent);
        });

        connection.Reconnecting += error =>
        {
            if (error is not null)
            {
                _logger?.LogWarning(error, "SignalR chat connection lost; reconnecting.");
            }

            State = ChatConnectionState.Reconnecting;
            return Task.CompletedTask;
        };

        connection.Reconnected += _ =>
        {
            State = ChatConnectionState.Connected;
            return Task.CompletedTask;
        };

        connection.Closed += error =>
        {
            if (error is not null)
            {
                _logger?.LogWarning(error, "SignalR chat connection closed with error.");
            }

            State = ChatConnectionState.Disconnected;
            return Task.CompletedTask;
        };

        return connection;
    }

    private async Task<string?> ResolveAccessTokenAsync()
    {
        var currentToken = await _sessionStore.GetAccessTokenAsync(CancellationToken.None).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(currentToken) &&
            await _sessionStore.HasValidTokenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            return currentToken;
        }

        if (_refreshCoordinator is not null)
        {
            var outcome = await _refreshCoordinator.RefreshAsync(currentToken, CancellationToken.None).ConfigureAwait(false);
            if (outcome.Kind == RefreshOutcomeKind.Refreshed && !string.IsNullOrWhiteSpace(outcome.AccessToken))
            {
                return outcome.AccessToken;
            }
        }

        return currentToken;
    }

    private static async Task DisposeConnectionSafeAsync(HubConnection connection)
    {
        try
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup on failed start or teardown.
        }
    }
}
