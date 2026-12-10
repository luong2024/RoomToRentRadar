using System.Net.Http.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Client.Adapters;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Client.Adapters.Realtime;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Responses.Auth;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.ClientAdapters.Realtime;

/// <summary>
/// US14 / T14.2: tests for <see cref="SignalRChatConnection"/> lifecycle, DI registration,
/// unauthenticated no-op behavior, and real-time event reception against <see cref="TestApiFactory"/>.
/// </summary>
[TestFixture]
public class SignalRChatConnectionTests
{
    private const string Password = "StrongPass123";

    private TestApiFactory _factory = null!;
    private readonly List<ServiceProvider> _providers = [];

    [SetUp]
    public void SetUp()
    {
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = true,
            DisableMediaBackgroundJobs = true
        });
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var provider in _providers)
        {
            provider.Dispose();
        }

        _providers.Clear();
        _factory.Dispose();
    }

    [Test]
    public void AddClientAdapters_RegistersIChatRealtimeConnectionAsSignalRChatConnection()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(new InMemorySessionStore());
        services.AddClientAdapters(new ApiOptions());
        using var provider = services.BuildServiceProvider();

        Assert.That(provider.GetRequiredService<IChatRealtimeConnection>(), Is.InstanceOf<SignalRChatConnection>());
    }

    [Test]
    public async Task StartAsync_WithoutSessionToken_RemainsDisconnectedWithoutThrowing()
    {
        var session = new InMemorySessionStore();
        await using var connection = new SignalRChatConnection(new ApiOptions(), session);

        await connection.StartAsync();

        Assert.That(connection.State, Is.EqualTo(ChatConnectionState.Disconnected));
    }

    [Test]
    [CancelAfter(20000)]
    public async Task SignalRChatConnection_ReceivesMessageAndReadEventsFromRealHub()
    {
        var landlord = await CreateClientAsync("landlord-sig@example.com", "Chủ Trọ SignalR", UserRole.Landlord);
        var student = await CreateClientAsync("student-sig@ictu.edu.vn", "Sinh Viên SignalR", UserRole.Student);
        SeedRoom(landlord.UserId, "room-sig-1");

        var conv = await student.Chat.StartConversationAsync("room-sig-1");

        await using var landlordRealtime = CreateRealtimeConnection(landlord.Session);
        await using var studentRealtime = CreateRealtimeConnection(student.Session);

        var msgTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var readTcs = new TaskCompletionSource<ConversationReadEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var states = new List<ChatConnectionState>();

        landlordRealtime.StateChanged += (_, state) => states.Add(state);
        landlordRealtime.MessageReceived += (_, msg) => msgTcs.TrySetResult(msg);
        studentRealtime.ConversationRead += (_, evt) => readTcs.TrySetResult(evt);

        await landlordRealtime.StartAsync();
        await studentRealtime.StartAsync();

        Assert.That(landlordRealtime.State, Is.EqualTo(ChatConnectionState.Connected));

        var sent = await student.Chat.SendMessageAsync(
            conv.Id,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Em muốn hỏi tiền điện nước ạ"));

        var received = await msgTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(received.Id, Is.EqualTo(sent.Id));
            Assert.That(received.ConversationId, Is.EqualTo(conv.Id));
            Assert.That(received.Body, Is.EqualTo("Em muốn hỏi tiền điện nước ạ"));
        });

        await landlord.Chat.MarkConversationReadAsync(conv.Id);
        var readEvent = await readTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(readEvent.ConversationId, Is.EqualTo(conv.Id));
            Assert.That(readEvent.UserId, Is.EqualTo(landlord.UserId));
        });

        await landlordRealtime.StopAsync();
        Assert.That(landlordRealtime.State, Is.EqualTo(ChatConnectionState.Disconnected));
        Assert.That(states, Does.Contain(ChatConnectionState.Connected));
        Assert.That(states, Does.Contain(ChatConnectionState.Disconnected));
    }

    [Test]
    [CancelAfter(20000)]
    public async Task StartAsync_ExpiredAccessTokenWithValidRefreshToken_RefreshesAndConnectsToHub()
    {
        var landlord = await CreateClientAsync("landlord-exp@example.com", "Chủ Trọ Exp", UserRole.Landlord);
        var student = await CreateClientAsync("student-exp@ictu.edu.vn", "Sinh Viên Exp", UserRole.Student);
        SeedRoom(landlord.UserId, "room-exp-1");
        var conv = await student.Chat.StartConversationAsync("room-exp-1");

        var currentRefresh = await landlord.Session.GetRefreshTokenAsync();
        var currentProfile = await landlord.Session.GetCachedUserProfileAsync();
        var expiredJwt = _factory.Jwt.CreateExpiredToken(landlord.UserId, role: "Landlord", isVerified: true);
        await landlord.Session.SaveSessionAsync(new AuthTokensDto(
            expiredJwt,
            currentRefresh!,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddDays(7),
            currentProfile!));

        await using var landlordRealtime = CreateRealtimeConnection(landlord.Session, landlord.Refresh);
        var msgTcs = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        landlordRealtime.MessageReceived += (_, msg) => msgTcs.TrySetResult(msg);

        await landlordRealtime.StartAsync();

        var refreshedAccessToken = await landlord.Session.GetAccessTokenAsync();
        Assert.That(landlordRealtime.State, Is.EqualTo(ChatConnectionState.Connected));
        Assert.That(refreshedAccessToken, Is.Not.Null.And.Not.EqualTo(expiredJwt));

        var sent = await student.Chat.SendMessageAsync(
            conv.Id,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin nhắn sau khi refresh"));
        var received = await msgTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(received.Id, Is.EqualTo(sent.Id));
    }

    [Test]
    [CancelAfter(20000)]
    public async Task StartAsync_ExpiredAccessTokenAndInvalidRefreshToken_ClearsSessionAndStaysDisconnected()
    {
        var student = await CreateClientAsync("student-rev@ictu.edu.vn", "Sinh Viên Rev", UserRole.Student);
        var currentProfile = await student.Session.GetCachedUserProfileAsync();
        var expiredJwt = _factory.Jwt.CreateExpiredToken(student.UserId, role: "Student", isVerified: true);
        await student.Session.SaveSessionAsync(new AuthTokensDto(
            expiredJwt,
            "invalid-refresh-token",
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddDays(7),
            currentProfile!));

        await using var realtime = CreateRealtimeConnection(student.Session, student.Refresh);

        await realtime.StartAsync();

        var remainingToken = await student.Session.GetAccessTokenAsync();
        Assert.Multiple(() =>
        {
            Assert.That(realtime.State, Is.EqualTo(ChatConnectionState.Disconnected));
            Assert.That(remainingToken, Is.Null);
        });
    }

    [Test]
    [CancelAfter(20000)]
    public async Task StartAsync_WhileReconnecting_DoesNotReplaceConnectionOrDuplicateMessages()
    {
        var landlord = await CreateClientAsync("landlord-rec@example.com", "Chủ Trọ Rec", UserRole.Landlord);
        var student = await CreateClientAsync("student-rec@ictu.edu.vn", "Sinh Viên Rec", UserRole.Student);
        SeedRoom(landlord.UserId, "room-rec-1");
        var conv = await student.Chat.StartConversationAsync("room-rec-1");

        using var transportControl = new ControllableSseHandler(() => _factory.WebApp.Server.CreateHandler());
        await using var landlordRealtime = new SignalRChatConnection(
            new ApiOptions { BaseUrl = _factory.WebApp.Server.BaseAddress },
            landlord.Session,
            landlord.Refresh,
            configureConnection: options =>
            {
                options.Transports = HttpTransportType.ServerSentEvents;
                options.HttpMessageHandlerFactory = _ => transportControl;
            });

        var reconnectingTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reconnectedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedMessages = new List<MessageDto>();

        landlordRealtime.StateChanged += (_, state) =>
        {
            if (state == ChatConnectionState.Reconnecting)
            {
                reconnectingTcs.TrySetResult();
            }
            else if (state == ChatConnectionState.Connected && reconnectingTcs.Task.IsCompleted)
            {
                reconnectedTcs.TrySetResult();
            }
        };
        landlordRealtime.MessageReceived += (_, msg) =>
        {
            lock (receivedMessages)
            {
                receivedMessages.Add(msg);
            }
        };

        await landlordRealtime.StartAsync();
        Assert.That(landlordRealtime.State, Is.EqualTo(ChatConnectionState.Connected));

        transportControl.FailNegotiate = true;
        transportControl.BreakActiveStream();
        await reconnectingTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // While SignalR automatic reconnect is backing off, calling StartAsync again must not leak or throw.
        await landlordRealtime.StartAsync();
        Assert.That(landlordRealtime.State, Is.EqualTo(ChatConnectionState.Reconnecting));

        transportControl.FailNegotiate = false;
        await reconnectedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await student.Chat.SendMessageAsync(
            conv.Id,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin sau khi reconnect"));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            lock (receivedMessages)
            {
                if (receivedMessages.Count > 0)
                {
                    break;
                }
            }

            await Task.Delay(50);
        }

        await Task.Delay(200);
        lock (receivedMessages)
        {
            Assert.That(receivedMessages, Has.Count.EqualTo(1));
        }
    }

    [Test]
    [CancelAfter(10000)]
    public async Task DisposeAsync_ConcurrentWithPendingStopAsync_DoesNotThrowObjectDisposedException()
    {
        var startGate = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = new BlockingAccessTokenSessionStore(startGate.Task);
        var connection = new SignalRChatConnection(new ApiOptions(), session);

        var startTask = connection.StartAsync();
        var stopTask = Task.Run(async () => await connection.StopAsync());
        await Task.Delay(50);

        await connection.DisposeAsync();
        startGate.TrySetResult(null);

        await startTask;
        await stopTask;
        Assert.That(connection.State, Is.EqualTo(ChatConnectionState.Disconnected));
    }

    private SignalRChatConnection CreateRealtimeConnection(
        ISessionStore session,
        TokenRefreshCoordinator? refreshCoordinator = null)
    {
        return new SignalRChatConnection(
            new ApiOptions { BaseUrl = _factory.WebApp.Server.BaseAddress },
            session,
            refreshCoordinator,
            configureConnection: options =>
            {
                options.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.WebApp.Server.CreateHandler();
            });
    }

    private async Task<(string UserId, InMemorySessionStore Session, TokenRefreshCoordinator Refresh, IChatGateway Chat)> CreateClientAsync(
        string email,
        string fullName,
        UserRole role)
    {
        var session = new InMemorySessionStore();
        var services = new ServiceCollection();
        services.AddSingleton<ISessionStore>(session);
        services.ConfigureHttpClientDefaults(builder =>
            builder.ConfigurePrimaryHttpMessageHandler(() => _factory.WebApp.Server.CreateHandler()));
        services.AddClientAdapters(new ApiOptions { BaseUrl = _factory.WebApp.Server.BaseAddress });

        var provider = services.BuildServiceProvider();
        _providers.Add(provider);

        var auth = provider.GetRequiredService<IAuthGateway>();
        await auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role.ToString(), role == UserRole.Landlord ? "0912345678" : null, AcceptedTerms: true, TermsVersion: "1.0"));
        var tokens = await auth.VerifyEmailAsync(new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        await session.SaveSessionAsync(tokens);

        return (
            tokens.User.Id,
            session,
            provider.GetRequiredService<TokenRefreshCoordinator>(),
            provider.GetRequiredService<IChatGateway>());
    }

    private void SeedRoom(string landlordId, string roomId)
    {
        using var db = _factory.OpenDatabaseConnection();
        using var cmd = db.Connection.CreateCommand();
        var now = DateTime.UtcNow.ToString("O");
        cmd.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude,
                Status, NeedsReReview, IsSafetyVerified, VerifiedAtUtc, PublishedAtUtc,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, @title, 'BoardingRoom', 1800000, 1800000, 20.0,
                'Tân Thịnh', 'Tân Thịnh', 'TP. Thái Nguyên', 21.5851, 105.8066,
                'Available', 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {roomId}");
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private sealed class BlockingAccessTokenSessionStore(Task<string?> accessTokenTask) : ISessionStore
    {
        public Task<bool> SaveSessionAsync(AuthTokensDto tokens, CancellationToken ct = default) => Task.FromResult(true);
        public Task<string?> GetAccessTokenAsync(CancellationToken ct = default) => accessTokenTask;
        public Task<string?> GetRefreshTokenAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<UserProfileDto?> GetCachedUserProfileAsync(CancellationToken ct = default) => Task.FromResult<UserProfileDto?>(null);
        public Task<bool> HasValidTokenAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task ClearSessionAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class ControllableSseHandler(Func<HttpMessageHandler> innerFactory) : HttpMessageHandler
    {
        private readonly HttpMessageHandler _inner = innerFactory();
        private readonly List<BreakableHttpContent> _streams = [];

        public bool FailNegotiate { get; set; }

        public void BreakActiveStream()
        {
            lock (_streams)
            {
                foreach (var stream in _streams)
                {
                    stream.TriggerBreak();
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (FailNegotiate && path.EndsWith("/negotiate", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable);
            }

            var invoker = new HttpMessageInvoker(_inner, disposeHandler: false);
            var response = await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (request.Method == HttpMethod.Get &&
                path.Equals("/hubs/chat", StringComparison.OrdinalIgnoreCase) &&
                response.IsSuccessStatusCode)
            {
                var wrapped = new BreakableHttpContent(response.Content);
                lock (_streams)
                {
                    _streams.Add(wrapped);
                }

                response.Content = wrapped;
            }

            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }

        private sealed class BreakableHttpContent(HttpContent inner) : HttpContent
        {
            private BreakableStream? _stream;

            public void TriggerBreak() => _stream?.TriggerBreak();

            protected override async Task<Stream> CreateContentReadStreamAsync()
            {
                var underlying = await inner.ReadAsStreamAsync().ConfigureAwait(false);
                _stream = new BreakableStream(underlying);
                return _stream;
            }

            protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
                inner.CopyToAsync(stream, context);

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private sealed class BreakableStream(Stream inner) : Stream
        {
            private volatile bool _broken;

            public void TriggerBreak()
            {
                _broken = true;
                inner.Dispose();
            }

            public override bool CanRead => inner.CanRead;
            public override bool CanSeek => inner.CanSeek;
            public override bool CanWrite => inner.CanWrite;
            public override long Length => inner.Length;
            public override long Position { get => inner.Position; set => inner.Position = value; }
            public override void Flush() => inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _broken ? throw new IOException("Simulated stream drop.") : inner.Read(buffer, offset, count);
            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                _broken ? throw new IOException("Simulated stream drop.") : await inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
                _broken ? throw new IOException("Simulated stream drop.") : await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
            public override void SetLength(long value) => inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        }
    }
}
