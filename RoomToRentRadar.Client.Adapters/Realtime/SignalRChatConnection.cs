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
    private static readonly TimeSpan TokenExpirySkew = TimeSpan.FromSeconds(30);

    private readonly ApiOptions _options;
    private readonly ISessionStore _sessionStore;
    private readonly TokenRefreshCoordinator? _refreshCoordinator;
    private readonly Action<HttpConnectionOptions>? _configureConnection;
    private readonly ILogger<SignalRChatConnection>? _logger;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly object _stateGate = new();

    private HubConnection? _hubConnection;
    private ChatConnectionState _state = ChatConnectionState.Disconnected;
    private int _disposeState;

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
        get
        {
            lock (_stateGate)
            {
                return _state;
            }
        }
        private set
        {
            lock (_stateGate)
            {
                if (_state == value)
                {
                    return;
                }

                _state = value;
            }

            StateChanged?.Invoke(this, value);
        }
    }

    private bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    public event EventHandler<MessageDto>? MessageReceived;

    public event EventHandler<ConversationReadEvent>? ConversationRead;

    public event EventHandler<ChatConnectionState>? StateChanged;

    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsDisposed)
            {
                State = ChatConnectionState.Disconnected;
                return;
            }

            if (State is ChatConnectionState.Connected or ChatConnectionState.Connecting or ChatConnectionState.Reconnecting)
            {
                return;
            }

            var token = await ResolveAccessTokenAsync().ConfigureAwait(false);
            if (IsDisposed || string.IsNullOrWhiteSpace(token))
            {
                State = ChatConnectionState.Disconnected;
                return;
            }

            var staleConnection = Interlocked.Exchange(ref _hubConnection, null);
            if (staleConnection is not null)
            {
                await DisposeConnectionSafeAsync(staleConnection).ConfigureAwait(false);
            }

            State = ChatConnectionState.Connecting;
            var connection = BuildHubConnection();
            Volatile.Write(ref _hubConnection, connection);

            try
            {
                await connection.StartAsync(ct).ConfigureAwait(false);
                if (IsDisposed)
                {
                    if (ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
                    {
                        Volatile.Write(ref _hubConnection, null);
                    }

                    await DisposeConnectionSafeAsync(connection).ConfigureAwait(false);
                    State = ChatConnectionState.Disconnected;
                    return;
                }

                State = ChatConnectionState.Connected;
            }
            catch
            {
                if (ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
                {
                    Volatile.Write(ref _hubConnection, null);
                    State = ChatConnectionState.Disconnected;
                }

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
        if (IsDisposed)
        {
            return;
        }

        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var connection = Interlocked.Exchange(ref _hubConnection, null);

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
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        var connection = Interlocked.Exchange(ref _hubConnection, null);
        State = ChatConnectionState.Disconnected;

        if (connection is not null)
        {
            _ = DisposeConnectionSafeAsync(connection);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
        {
            return;
        }

        var connection = Interlocked.Exchange(ref _hubConnection, null);
        State = ChatConnectionState.Disconnected;

        if (connection is not null)
        {
            await DisposeConnectionSafeAsync(connection).ConfigureAwait(false);
        }
    }

    private HubConnection BuildHubConnection()
    {
        var hubUri = new Uri(_options.BaseUrl, "/hubs/chat");
        HubConnection? connection = null;
        connection = new HubConnectionBuilder()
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
            if (IsDisposed || !ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
            {
                return;
            }

            MessageReceived?.Invoke(this, message);
        });

        connection.On<ConversationReadEvent>(ConversationReadMethod, readEvent =>
        {
            if (IsDisposed || !ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
            {
                return;
            }

            ConversationRead?.Invoke(this, readEvent);
        });

        connection.Reconnecting += error =>
        {
            if (IsDisposed || !ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
            {
                return Task.CompletedTask;
            }

            if (error is not null)
            {
                _logger?.LogWarning(error, "SignalR chat connection lost; reconnecting.");
            }

            State = ChatConnectionState.Reconnecting;
            return Task.CompletedTask;
        };

        connection.Reconnected += _ =>
        {
            if (IsDisposed || !ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
            {
                return Task.CompletedTask;
            }

            State = ChatConnectionState.Connected;
            return Task.CompletedTask;
        };

        connection.Closed += error =>
        {
            if (!ReferenceEquals(Volatile.Read(ref _hubConnection), connection))
            {
                return Task.CompletedTask;
            }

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
        var now = DateTimeOffset.UtcNow;
        if (!string.IsNullOrWhiteSpace(currentToken) &&
            !IsJwtAccessTokenExpiredOrExpiring(currentToken, now, TokenExpirySkew) &&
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

            if (outcome.Kind is RefreshOutcomeKind.SignedOut or RefreshOutcomeKind.NoSession)
            {
                return null;
            }

            return !string.IsNullOrWhiteSpace(currentToken) &&
                !IsJwtAccessTokenExpiredOrExpiring(currentToken, DateTimeOffset.UtcNow, TimeSpan.Zero)
                ? currentToken
                : null;
        }

        if (!string.IsNullOrWhiteSpace(currentToken) &&
            !IsJwtAccessTokenExpiredOrExpiring(currentToken, now, TimeSpan.Zero) &&
            await _sessionStore.HasValidTokenAsync(CancellationToken.None).ConfigureAwait(false))
        {
            return currentToken;
        }

        return null;
    }

    private static bool IsJwtAccessTokenExpiredOrExpiring(string token, DateTimeOffset utcNow, TimeSpan clockSkew)
    {
        var parts = token.Trim().Split('.');
        if (parts.Length != 3 || string.IsNullOrWhiteSpace(parts[1]))
        {
            return false;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            var padding = (4 - (payload.Length % 4)) % 4;
            if (padding > 0)
            {
                payload = payload + new string('=', padding);
            }

            var bytes = Convert.FromBase64String(payload);
            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.TryGetProperty("exp", out var expElement) &&
                expElement.TryGetInt64(out var expUnixSeconds))
            {
                var expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expUnixSeconds);
                return expiresAtUtc <= utcNow + clockSkew;
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return false;
        }

        return false;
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
