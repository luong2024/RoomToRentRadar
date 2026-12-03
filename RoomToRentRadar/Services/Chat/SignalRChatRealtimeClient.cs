using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Constants;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Shared.Chat;
using RoomToRentRadar.Shared.Serialization;

namespace RoomToRentRadar.Services.Chat;

public sealed class SignalRChatRealtimeClient(ITokenStore tokenStore) : IChatRealtimeClient
{
    private readonly SemaphoreSlim _connectionLock = new(1, 1);
    private HubConnection? _connection;

    public event Action<ChatMessageDto>? MessageReceived;
    public event Action<ChatConversationDto>? ConversationUpdated;

    public async Task EnsureConnectedAsync(CancellationToken cancellationToken = default)
    {
        await _connectionLock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is not null)
            {
                if (_connection.State == HubConnectionState.Disconnected)
                {
                    await _connection.StartAsync(cancellationToken);
                }

                return;
            }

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

            connection.On<ChatMessageDto>(ChatRules.MessageReceivedEvent, msg =>
            {
                MainThread.BeginInvokeOnMainThread(() => MessageReceived?.Invoke(msg));
            });

            connection.On<ChatConversationDto>(ChatRules.ConversationUpdatedEvent, conv =>
            {
                MainThread.BeginInvokeOnMainThread(() => ConversationUpdated?.Invoke(conv));
            });

            await connection.StartAsync(cancellationToken);
            _connection = connection;
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    public async Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        await EnsureConnectedAsync(cancellationToken);
        if (_connection is { State: HubConnectionState.Connected })
        {
            await _connection.InvokeAsync("JoinConversationAsync", conversationId, cancellationToken);
        }
    }

    public async Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default)
    {
        if (_connection is { State: HubConnectionState.Connected })
        {
            await _connection.InvokeAsync("LeaveConversationAsync", conversationId, cancellationToken);
        }
    }

    public async Task DisconnectAsync()
    {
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

    public ValueTask DisposeAsync()
    {
        _connectionLock.Dispose();
        return _connection?.DisposeAsync() ?? ValueTask.CompletedTask;
    }
}
