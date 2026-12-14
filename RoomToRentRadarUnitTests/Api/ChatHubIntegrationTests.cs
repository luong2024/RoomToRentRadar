using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Chat;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US14 / T14.2: integration tests for SignalR <c>/hubs/chat</c>, online real-time delivery,
/// offline FCM push fallback, read receipts, JWT query-string auth, and audit log redaction
/// (<c>ADR-009</c>, <c>BR-CHT-02</c>, <c>BR-CHT-06</c>).
/// </summary>
[TestFixture]
public class ChatHubIntegrationTests
{
    private const string Password = "StrongPass123";

    private TestApiFactory _factory = null!;
    private SpyPushNotificationPort _pushSpy = null!;

    [SetUp]
    public void SetUp()
    {
        _pushSpy = new SpyPushNotificationPort();
        _factory = new TestApiFactory(new TestApiHostOptions
        {
            SeedDemoRooms = false,
            SeedExtendedDemoData = false,
            SeedDemoPhotos = false,
            UseMockPush = false,
            DisableMediaBackgroundJobs = true,
            ConfigureWebHost = webHost =>
            {
                webHost.ConfigureServices(services =>
                {
                    services.Replace(ServiceDescriptor.Singleton<IPushNotificationPort>(_pushSpy));
                });
            }
        });
    }

    [TearDown]
    public void TearDown()
    {
        _factory.Dispose();
    }

    [Test]
    public async Task ChatHub_AnonymousConnection_RejectedWithUnauthorized()
    {
        await using var hub = BuildHubConnection(accessToken: null);

        var ex = Assert.ThrowsAsync<HttpRequestException>(async () => await hub.StartAsync());

        Assert.That(ex!.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task ChatHub_ExpiredOrMalformedToken_RejectedWithUnauthorized()
    {
        var expiredToken = _factory.Jwt.CreateExpiredToken("user-expired", "Student");
        await using var expiredHub = BuildHubConnection(expiredToken);
        await using var malformedHub = BuildHubConnection("not-a-valid-jwt");

        var expiredEx = Assert.ThrowsAsync<HttpRequestException>(async () => await expiredHub.StartAsync());
        var malformedEx = Assert.ThrowsAsync<HttpRequestException>(async () => await malformedHub.StartAsync());

        Assert.Multiple(() =>
        {
            Assert.That(expiredEx!.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(malformedEx!.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task RestEndpoint_QueryAccessTokenOutsideHub_RejectedWithUnauthorized()
    {
        var student = await RegisterUserAsync("rest-query-auth@ictu.edu.vn", "Rest Query", UserRole.Student);

        var resp = await _factory.Client.GetAsync($"/api/me/conversations?access_token={Uri.EscapeDataString(student.Token)}");

        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_BothParticipantsOnline_DeliversMessageRealtimeAndSkipsFcmPush()
    {
        var landlord = await RegisterUserAsync("landlord-rt@example.com", "Chủ Trọ RT", UserRole.Landlord);
        var student = await RegisterUserAsync("student-rt@ictu.edu.vn", "Sinh Viên RT", UserRole.Student);
        SeedRoom(landlord.UserId, "room-rt-1", ListingStatus.Available);
        await RegisterDeviceAsync(landlord.Token, Guid.NewGuid(), "fcm-landlord-online");

        var conversationId = await StartConversationAsync(student.Token, "room-rt-1");

        await using var landlordHub = BuildHubConnection(landlord.Token);
        await using var studentHub = BuildHubConnection(student.Token);
        await using var outsiderHub = BuildHubConnection(
            (await RegisterUserAsync("outsider-rt@ictu.edu.vn", "Người Ngoài", UserRole.Student)).Token);

        var landlordReceived = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var studentEchoed = false;
        var outsiderReceived = false;

        landlordHub.On<MessageDto>("MessageReceived", msg => landlordReceived.TrySetResult(msg));
        studentHub.On<MessageDto>("MessageReceived", _ => studentEchoed = true);
        outsiderHub.On<MessageDto>("MessageReceived", _ => outsiderReceived = true);

        await landlordHub.StartAsync();
        await studentHub.StartAsync();
        await outsiderHub.StartAsync();

        var clientMessageId = Guid.NewGuid().ToString("D");
        var sendResp = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(clientMessageId, "Phòng còn trống không ạ?"));
        Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var delivered = await landlordReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(150);

        Assert.Multiple(() =>
        {
            Assert.That(delivered.ConversationId, Is.EqualTo(conversationId));
            Assert.That(delivered.SenderId, Is.EqualTo(student.UserId));
            Assert.That(delivered.ClientMessageId, Is.EqualTo(clientMessageId));
            Assert.That(delivered.Body, Is.EqualTo("Phòng còn trống không ạ?"));
            Assert.That(studentEchoed, Is.False);
            Assert.That(outsiderReceived, Is.False);
            Assert.That(_pushSpy.Calls, Is.Empty, "Online recipient must NOT receive FCM push.");
        });
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_RecipientOffline_TriggersLocalizedFcmPushFallback()
    {
        var landlord = await RegisterUserAsync("landlord-off@example.com", "Chủ Trọ Offline", UserRole.Landlord);
        var student = await RegisterUserAsync("student-off@ictu.edu.vn", "Sinh Viên Offline", UserRole.Student);
        SeedRoom(landlord.UserId, "room-off-1", ListingStatus.Available);
        await RegisterDeviceAsync(landlord.Token, Guid.NewGuid(), "fcm-landlord-offline");

        var conversationId = await StartConversationAsync(student.Token, "room-off-1");

        // Connect and then disconnect landlord so we verify disconnection clears active presence.
        await using (var landlordHub = BuildHubConnection(landlord.Token))
        {
            await landlordHub.StartAsync();
            await landlordHub.StopAsync();
        }

        // Wait briefly for server disconnect teardown to clear tracker.
        await Task.Delay(100);

        var sendResp = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Em hẹn tối nay xem phòng ạ"));
        Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        Assert.That(_pushSpy.Calls, Has.Count.EqualTo(1));
        var push = _pushSpy.Calls[0];
        Assert.Multiple(() =>
        {
            Assert.That(push.Tokens, Is.EqualTo(new[] { "fcm-landlord-offline" }));
            Assert.That(push.Message.Type, Is.EqualTo(NotificationType.NewMessage));
            Assert.That(push.Message.TargetType, Is.EqualTo(NotificationTargetType.Conversation));
            Assert.That(push.Message.TargetId, Is.EqualTo(conversationId));
            Assert.That(push.Message.Title, Does.Contain("Sinh Viên Offline"));
            Assert.That(push.Message.Body, Is.EqualTo("Em hẹn tối nay xem phòng ạ"));
        });
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_MarkConversationRead_PushesConversationReadToOtherParticipant()
    {
        var landlord = await RegisterUserAsync("landlord-read@example.com", "Chủ Trọ Read", UserRole.Landlord);
        var student = await RegisterUserAsync("student-read@ictu.edu.vn", "Sinh Viên Read", UserRole.Student);
        SeedRoom(landlord.UserId, "room-read-1", ListingStatus.Available);
        var conversationId = await StartConversationAsync(student.Token, "room-read-1");

        await using var studentHub = BuildHubConnection(student.Token);
        var readReceived = new TaskCompletionSource<ReadReceiptPayload>(TaskCreationOptions.RunContinuationsAsynchronously);
        studentHub.On<ReadReceiptPayload>("ConversationRead", payload => readReceived.TrySetResult(payload));
        await studentHub.StartAsync();

        var readResp = await SendAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/read", landlord.Token);
        Assert.That(readResp.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var receipt = await readReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Multiple(() =>
        {
            Assert.That(receipt.ConversationId, Is.EqualTo(conversationId));
            Assert.That(receipt.UserId, Is.EqualTo(landlord.UserId));
            Assert.That(receipt.LastReadAtUtc, Is.GreaterThan(DateTime.UtcNow.AddMinutes(-5)));
        });
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_NegotiateWithAccessTokenQuery_NeverLogsTokenInAuditLogs()
    {
        var student = await RegisterUserAsync("audit-hub@ictu.edu.vn", "Audit Hub", UserRole.Student);

        await using var hub = BuildHubConnection(student.Token);
        await hub.StartAsync();
        await hub.StopAsync();

        using var db = _factory.OpenDatabaseConnection();
        await using var cmd = db.Connection.CreateCommand();
        cmd.CommandText = "SELECT EntityType, DetailsJson FROM AuditLogs WHERE EntityType = 'hubs' OR DetailsJson LIKE '%access_token%';";
        await using var reader = await cmd.ExecuteReaderAsync();
        var rowCount = 0;
        while (await reader.ReadAsync())
        {
            rowCount++;
            var details = reader.IsDBNull(1) ? null : reader.GetString(1);
            Assert.That(details, Is.Null.Or.Not.Contains("access_token"));
            Assert.That(details, Is.Null.Or.Not.Contains(student.Token));
        }

        Assert.That(rowCount, Is.GreaterThanOrEqualTo(1), "Expected at least one /hubs audit entry to be verified.");
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_MultiConnectionPerUser_OnlyFallsBackToPushAfterLastConnectionCloses()
    {
        var landlord = await RegisterUserAsync("landlord-multi@example.com", "Chủ Trọ Multi", UserRole.Landlord);
        var student = await RegisterUserAsync("student-multi@ictu.edu.vn", "Sinh Viên Multi", UserRole.Student);
        SeedRoom(landlord.UserId, "room-multi-1", ListingStatus.Available);
        await RegisterDeviceAsync(landlord.Token, Guid.NewGuid(), "fcm-landlord-multi");
        var conversationId = await StartConversationAsync(student.Token, "room-multi-1");

        await using var hub1 = BuildHubConnection(landlord.Token);
        await using var hub2 = BuildHubConnection(landlord.Token);
        var secondDeviceReceived = new TaskCompletionSource<MessageDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub2.On<MessageDto>("MessageReceived", msg => secondDeviceReceived.TrySetResult(msg));

        await hub1.StartAsync();
        await hub2.StartAsync();

        // Close first socket while second remains active -> still online, no FCM push.
        await hub1.StopAsync();
        await Task.Delay(100);

        var firstSend = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin khi còn 1 kết nối"));
        Assert.That(firstSend.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var received = await secondDeviceReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(received.Body, Is.EqualTo("Tin khi còn 1 kết nối"));
        Assert.That(_pushSpy.Calls, Is.Empty);

        // Close second (last) socket -> offline, triggers FCM push.
        await hub2.StopAsync();
        await Task.Delay(100);

        var secondSend = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Tin khi đã offline hết"));
        Assert.That(secondSend.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(_pushSpy.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    [CancelAfter(15000)]
    public async Task ChatHub_IdempotentResendWhileOnline_BroadcastsMessageReceivedOnlyOnce()
    {
        var landlord = await RegisterUserAsync("landlord-idem@example.com", "Chủ Trọ Idem", UserRole.Landlord);
        var student = await RegisterUserAsync("student-idem@ictu.edu.vn", "Sinh Viên Idem", UserRole.Student);
        SeedRoom(landlord.UserId, "room-idem-1", ListingStatus.Available);
        var conversationId = await StartConversationAsync(student.Token, "room-idem-1");

        await using var landlordHub = BuildHubConnection(landlord.Token);
        var receivedCount = 0;
        var firstReceived = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        landlordHub.On<MessageDto>("MessageReceived", _ =>
        {
            Interlocked.Increment(ref receivedCount);
            firstReceived.TrySetResult(true);
        });
        await landlordHub.StartAsync();

        var clientMsgId = Guid.NewGuid().ToString("D");
        var resp1 = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(clientMsgId, "Gửi 1 lần"));
        var resp2 = await SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/messages",
            student.Token,
            new SendMessageRequest(clientMsgId, "Gửi 1 lần"));

        await firstReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(150);

        Assert.Multiple(() =>
        {
            Assert.That(resp1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(resp2.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(receivedCount, Is.EqualTo(1));
        });
    }

    private HubConnection BuildHubConnection(string? accessToken)
    {
        var hubUrl = new Uri(_factory.WebApp.Server.BaseAddress, "/hubs/chat");
        return new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.Transports = HttpTransportType.ServerSentEvents | HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => _factory.WebApp.Server.CreateHandler();
                if (accessToken is not null)
                {
                    options.AccessTokenProvider = () => Task.FromResult<string?>(accessToken);
                }
            })
            .AddJsonProtocol(protocol =>
            {
                protocol.PayloadSerializerOptions.PropertyNameCaseInsensitive = true;
                protocol.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
                protocol.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
            })
            .Build();
    }

    private async Task<(string UserId, string Token)> RegisterUserAsync(string email, string fullName, UserRole role)
    {
        var resp = await _factory.Client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: Password,
            FullName: fullName,
            Role: role.ToString(),
            PhoneNumber: role == UserRole.Landlord ? "0912345678" : null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));
        resp.EnsureSuccessStatusCode();

        var verifyResp = await _factory.Client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest(email, _factory.EmailCapture.GetRequiredOtp(email)));
        verifyResp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString()!;
        var userId = doc.RootElement.GetProperty("user").GetProperty("id").GetString()!;
        return (userId, token);
    }

    private async Task RegisterDeviceAsync(string token, Guid installationId, string pushToken)
    {
        var resp = await SendJsonAsync(
            HttpMethod.Put,
            $"/api/me/devices/{installationId:D}",
            token,
            new RegisterDeviceRequest(pushToken, DevicePlatform.Android));
        resp.EnsureSuccessStatusCode();
    }

    private async Task<string> StartConversationAsync(string studentToken, string roomId)
    {
        var resp = await SendAsync(HttpMethod.Post, $"/api/rooms/{roomId}/conversations", studentToken);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    private void SeedRoom(string landlordId, string roomId, ListingStatus status)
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
                @status, 0, 1, @now, @now,
                @now, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {roomId}");
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@now", now);
        cmd.ExecuteNonQuery();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _factory.Client.SendAsync(req);
    }

    private async Task<HttpResponseMessage> SendJsonAsync<T>(HttpMethod method, string url, string token, T payload)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(payload);
        return await _factory.Client.SendAsync(req);
    }

    private sealed record ReadReceiptPayload(string ConversationId, string UserId, DateTime LastReadAtUtc);

    private sealed class SpyPushNotificationPort : IPushNotificationPort
    {
        public List<(IReadOnlyList<string> Tokens, PushMessage Message)> Calls { get; } = [];

        public Task<PushSendResult> SendAsync(
            IReadOnlyList<string> pushTokens,
            PushMessage message,
            CancellationToken ct = default)
        {
            lock (Calls)
            {
                Calls.Add((pushTokens.ToArray(), message));
            }

            return Task.FromResult(new PushSendResult(pushTokens.Count, Array.Empty<string>(), false));
        }
    }
}
