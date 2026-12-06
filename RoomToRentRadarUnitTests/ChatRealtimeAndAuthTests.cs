using Microsoft.AspNetCore.SignalR.Client;
using RoomToRentRadar.Models;
using RoomToRentRadar.Services.Api;
using RoomToRentRadar.Services.Auth;
using RoomToRentRadar.Services.Chat;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Chat;

namespace RoomToRentRadarUnitTests;

[TestFixture]
public sealed class ChatRealtimeAndAuthTests
{
    [Test]
    public async Task SignalRChatRealtimeClient_AfterReconnect_RejoinsActiveConversationGroupsAndRaisesEvent()
    {
        var tokenStore = new InMemoryTokenStore { AccessToken = "jwt-token" };
        var hub = new FakeChatHubConnection();
        var client = new SignalRChatRealtimeClient(
            tokenStore,
            () => hub,
            action => action());

        var conv1 = Guid.NewGuid();
        var conv2 = Guid.NewGuid();
        var reconnectedFired = 0;
        client.Reconnected += () => reconnectedFired++;

        await client.JoinConversationAsync(conv1);
        await client.JoinConversationAsync(conv2);
        await client.LeaveConversationAsync(conv1);

        hub.Invocations.Clear();
        await hub.TriggerReconnectedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(hub.Invocations, Is.EqualTo(new[] { ("JoinConversationAsync", conv2) }));
            Assert.That(reconnectedFired, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SignalRChatRealtimeClient_DisconnectAsync_DisposesConnectionAndClearsTrackedGroups()
    {
        var tokenStore = new InMemoryTokenStore { AccessToken = "jwt-token" };
        var hubs = new List<FakeChatHubConnection>();
        var client = new SignalRChatRealtimeClient(
            tokenStore,
            () =>
            {
                var h = new FakeChatHubConnection();
                hubs.Add(h);
                return h;
            },
            action => action());

        var convId = Guid.NewGuid();
        await client.JoinConversationAsync(convId);
        await client.DisconnectAsync();

        Assert.Multiple(() =>
        {
            Assert.That(hubs, Has.Count.EqualTo(1));
            Assert.That(hubs[0].Disposed, Is.True);
        });

        // Connecting again under a new session must not auto-join the previous user's conversations.
        await client.EnsureConnectedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(hubs, Has.Count.EqualTo(2));
            Assert.That(hubs[1].Invocations, Is.Empty);
        });
    }

    [Test]
    public async Task AuthService_SignOutAsync_DisconnectsRealtimeClientEvenWhenLogoutFails()
    {
        var tokenStore = new InMemoryTokenStore { AccessToken = "jwt-token", Role = AppUserRole.Student };
        var realtime = new RecordingRealtimeClient();
        var auth = new AuthService(new ThrowingLogoutAuthApiClient(), tokenStore, realtime);

        await auth.SignOutAsync();

        Assert.Multiple(() =>
        {
            Assert.That(realtime.DisconnectCalls, Is.EqualTo(1));
            Assert.That(tokenStore.AccessToken, Is.Null);
            Assert.That(auth.IsSignedIn, Is.False);
        });
    }

    [Test]
    public async Task AuthService_SignInAsync_DisconnectsPreviousRealtimeSession()
    {
        var tokenStore = new InMemoryTokenStore { AccessToken = "old-token", Role = AppUserRole.Student };
        var realtime = new RecordingRealtimeClient();
        var auth = new AuthService(new SucceedingLoginAuthApiClient(), tokenStore, realtime);

        await auth.SignInAsync("landlord@example.test", "Password1");

        Assert.Multiple(() =>
        {
            Assert.That(realtime.DisconnectCalls, Is.EqualTo(1));
            Assert.That(tokenStore.AccessToken, Is.EqualTo("new-jwt-token"));
            Assert.That(auth.CurrentRole, Is.EqualTo(AppUserRole.Landlord));
        });
    }

    private sealed class FakeChatHubConnection : IChatHubConnection
    {
        public HubConnectionState State { get; private set; } = HubConnectionState.Disconnected;
        public bool Disposed { get; private set; }
        public List<(string Method, Guid ConversationId)> Invocations { get; } = [];
        public event Func<string?, Task>? Reconnected;

        public void OnMessageReceived(Action<ChatMessageDto> handler) { }
        public void OnConversationUpdated(Action<ChatConversationDto> handler) { }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            State = HubConnectionState.Connected;
            return Task.CompletedTask;
        }

        public Task InvokeAsync(string methodName, Guid conversationId, CancellationToken cancellationToken = default)
        {
            Invocations.Add((methodName, conversationId));
            return Task.CompletedTask;
        }

        public Task TriggerReconnectedAsync() => Reconnected?.Invoke("new-conn-id") ?? Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            State = HubConnectionState.Disconnected;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingRealtimeClient : IChatRealtimeClient
    {
        public int DisconnectCalls { get; private set; }
        public event Action<ChatMessageDto>? MessageReceived { add { } remove { } }
        public event Action<ChatConversationDto>? ConversationUpdated { add { } remove { } }
        public event Action? Reconnected { add { } remove { } }

        public Task EnsureConnectedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task JoinConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LeaveConversationAsync(Guid conversationId, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task DisconnectAsync()
        {
            DisconnectCalls++;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class InMemoryTokenStore : ITokenStore
    {
        public string? AccessToken { get; set; }
        public AppUserRole? Role { get; set; }

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult(AccessToken);
        public Task<AppUserRole?> GetRoleAsync(CancellationToken cancellationToken = default) => Task.FromResult(Role);
        public Task SaveAsync(string accessToken, DateTime expiresAt, AppUserRole role, CancellationToken cancellationToken = default)
        {
            AccessToken = accessToken;
            Role = role;
            return Task.CompletedTask;
        }
        public Task ClearAsync(CancellationToken cancellationToken = default)
        {
            AccessToken = null;
            Role = null;
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingLogoutAuthApiClient : IAuthApiClient
    {
        public Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RegisterChallengeResponse> BeginRegistrationAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginResponse> VerifyRegistrationAsync(VerifyRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CancellationToken cancellationToken = default) => throw new HttpRequestException("offline");
    }

    private sealed class SucceedingLoginAuthApiClient : IAuthApiClient
    {
        public Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult<LoginResponse?>(new LoginResponse("new-jwt-token", DateTime.UtcNow.AddDays(1), "Chủ trọ", "landlord"));
        public Task<LoginResponse?> DemoLoginAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<RegisterChallengeResponse> BeginRegistrationAsync(RegisterRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<LoginResponse> VerifyRegistrationAsync(VerifyRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
