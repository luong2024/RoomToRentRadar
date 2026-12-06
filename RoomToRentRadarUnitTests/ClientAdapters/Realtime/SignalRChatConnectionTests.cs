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

    private SignalRChatConnection CreateRealtimeConnection(ISessionStore session)
    {
        return new SignalRChatConnection(
            new ApiOptions { BaseUrl = _factory.WebApp.Server.BaseAddress },
            session,
            refreshCoordinator: null,
            configureConnection: options =>
            {
                options.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.WebApp.Server.CreateHandler();
            });
    }

    private async Task<(string UserId, InMemorySessionStore Session, IChatGateway Chat)> CreateClientAsync(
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
        var tokens = await auth.RegisterAsync(new RegisterUserRequest(
            email, Password, fullName, role.ToString(), role == UserRole.Landlord ? "0912345678" : null));
        await session.SaveSessionAsync(tokens);

        return (tokens.User.Id, session, provider.GetRequiredService<IChatGateway>());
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
}
