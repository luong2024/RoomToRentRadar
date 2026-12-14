using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Chat;

namespace RoomToRentRadarUnitTests.Api;

/// <summary>
/// US14 / T14.1 end-to-end integration tests for the 6 chat REST endpoints:
/// startConversation, listMyConversations, getConversation, getConversationMessages,
/// sendMessage (idempotency + rate limit 429 + 30-day window), and markConversationRead.
/// </summary>
[TestFixture]
public class ConversationsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";
    private const string Password = "StrongPass123";

    private TestEmailSenderCapture _emailCapture = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _emailCapture = new TestEmailSenderCapture();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment("Development");
            webHost.UseSetting("DatabaseProvider", "Sqlite");
            webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
            webHost.UseSetting("Sqlite:SeedDemoRooms", "false");
            webHost.UseSetting("Sqlite:SeedExtendedDemoData", "false");
            webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
            webHost.UseSetting("Jwt:Issuer", "RoomToRentRadar.Api");
            webHost.UseSetting("Jwt:Audience", "RoomToRentRadar.Client");
            webHost.ConfigureServices(services => TestEmailSenderCapture.Register(services, _emailCapture));
        });
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task ChatEndpoints_AnonymousCaller_Returns401Unauthorized()
    {
        var startResp = await _client.PostAsync("/api/rooms/room-1/conversations", null);
        var listResp = await _client.GetAsync("/api/me/conversations");
        var getResp = await _client.GetAsync("/api/conversations/conv-1");
        var msgsResp = await _client.GetAsync("/api/conversations/conv-1/messages");
        var sendResp = await _client.PostAsJsonAsync("/api/conversations/conv-1/messages",
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Hello"));
        var readResp = await _client.PostAsync("/api/conversations/conv-1/read", null);

        Assert.Multiple(() =>
        {
            Assert.That(startResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(listResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(msgsResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(readResp.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task StartConversation_LandlordOrAdminRole_Returns403Forbidden()
    {
        var landlord = await RegisterUserAsync("landlord-chat@example.com", "Chủ Trọ", UserRole.Landlord);
        var adminToken = await SeedAdminAndGetTokenAsync("admin-chat@example.com");
        SeedRoom(landlord.UserId, "room-1", ListingStatus.Available, DateTime.UtcNow);

        var landlordStart = await SendAsync(HttpMethod.Post, "/api/rooms/room-1/conversations", landlord.Token);
        var adminStart = await SendAsync(HttpMethod.Post, "/api/rooms/room-1/conversations", adminToken);

        Assert.Multiple(() =>
        {
            Assert.That(landlordStart.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(adminStart.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test]
    public async Task FullChatFlow_StartSendListReadKeysetAndAntiIdor_WorksEndToEnd()
    {
        var landlord = await RegisterUserAsync("landlord-flow@example.com", "Chủ Trọ Flow", UserRole.Landlord);
        var student = await RegisterUserAsync("student-flow@ictu.edu.vn", "Sinh Viên Flow", UserRole.Student);
        var outsider = await RegisterUserAsync("outsider@ictu.edu.vn", "Người Lạ", UserRole.Student);

        SeedRoom(landlord.UserId, "room-chat-1", ListingStatus.Available, DateTime.UtcNow);
        SeedRoom(landlord.UserId, "room-rented-1", ListingStatus.Rented, DateTime.UtcNow);
        SeedRoom(landlord.UserId, "room-pending-1", ListingStatus.PendingReview, DateTime.UtcNow);

        // Unavailable public room -> 409 LISTING_NOT_AVAILABLE; hidden -> 404 ROOM_NOT_FOUND
        var rentedStart = await SendAsync(HttpMethod.Post, "/api/rooms/room-rented-1/conversations", student.Token);
        var pendingStart = await SendAsync(HttpMethod.Post, "/api/rooms/room-pending-1/conversations", student.Token);
        Assert.Multiple(() =>
        {
            Assert.That(rentedStart.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(pendingStart.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });

        // Start conversation: 201 Created then 200 OK
        var createResp = await SendAsync(HttpMethod.Post, "/api/rooms/room-chat-1/conversations", student.Token);
        var resumeResp = await SendAsync(HttpMethod.Post, "/api/rooms/room-chat-1/conversations", student.Token);
        Assert.Multiple(() =>
        {
            Assert.That(createResp.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(resumeResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });

        string conversationId;
        using (var doc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()))
        {
            var root = doc.RootElement;
            conversationId = root.GetProperty("id").GetString()!;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("room").GetProperty("id").GetString(), Is.EqualTo("room-chat-1"));
                Assert.That(root.GetProperty("room").GetProperty("status").GetString(), Is.EqualTo("Available"));
                Assert.That(root.GetProperty("otherParty").GetProperty("displayName").GetString(), Is.EqualTo("Chủ Trọ Flow"));
                Assert.That(root.GetProperty("otherParty").TryGetProperty("phoneNumber", out _), Is.False);
                Assert.That(root.GetProperty("canSend").GetBoolean(), Is.True);
            });
        }

        // Anti-IDOR: outsider gets 404 NOT_FOUND on all conversation endpoints
        var outsiderGet = await SendAsync(HttpMethod.Get, $"/api/conversations/{conversationId}", outsider.Token);
        var outsiderMsgs = await SendAsync(HttpMethod.Get, $"/api/conversations/{conversationId}/messages", outsider.Token);
        var outsiderSend = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", outsider.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Hack"));
        var outsiderRead = await SendAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/read", outsider.Token);

        Assert.Multiple(() =>
        {
            Assert.That(outsiderGet.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(outsiderMsgs.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(outsiderSend.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(outsiderRead.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        });

        // Student sends 2 messages + 1 idempotent retry
        var c1 = Guid.NewGuid().ToString("D");
        var c2 = Guid.NewGuid().ToString("D");
        var send1 = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
            new SendMessageRequest(c1, "  Tin 1  "));
        var send1Retry = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
            new SendMessageRequest(c1, "  Tin 1  "));
        var send2 = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
            new SendMessageRequest(c2, "Tin 2"));

        Assert.Multiple(() =>
        {
            Assert.That(send1.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(send1Retry.StatusCode, Is.EqualTo(HttpStatusCode.Created));
            Assert.That(send2.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        });

        using (var d1 = JsonDocument.Parse(await send1.Content.ReadAsStringAsync()))
        using (var d1r = JsonDocument.Parse(await send1Retry.Content.ReadAsStringAsync()))
        {
            Assert.That(d1.RootElement.GetProperty("id").GetString(), Is.EqualTo(d1r.RootElement.GetProperty("id").GetString()));
            Assert.That(d1.RootElement.GetProperty("body").GetString(), Is.EqualTo("Tin 1"));
        }

        // Landlord sees unreadCount = 2 in listMyConversations
        var landlordList = await SendAsync(HttpMethod.Get, "/api/me/conversations", landlord.Token);
        Assert.That(landlordList.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using (var listDoc = JsonDocument.Parse(await landlordList.Content.ReadAsStringAsync()))
        {
            var item = listDoc.RootElement.GetProperty("items")[0];
            Assert.Multiple(() =>
            {
                Assert.That(item.GetProperty("unreadCount").GetInt32(), Is.EqualTo(2));
                Assert.That(item.GetProperty("lastMessagePreview").GetString(), Is.EqualTo("Tin 2"));
            });
        }

        // Landlord marks read -> 204, unreadCount drops to 0
        var readOk = await SendAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/read", landlord.Token);
        Assert.That(readOk.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var landlordGet = await SendAsync(HttpMethod.Get, $"/api/conversations/{conversationId}", landlord.Token);
        using (var getDoc = JsonDocument.Parse(await landlordGet.Content.ReadAsStringAsync()))
        {
            Assert.That(getDoc.RootElement.GetProperty("unreadCount").GetInt32(), Is.EqualTo(0));
        }

        // Keyset paging newest-first (limit=1)
        var page1Resp = await SendAsync(HttpMethod.Get, $"/api/conversations/{conversationId}/messages?limit=1", landlord.Token);
        Assert.That(page1Resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        string nextBefore;
        using (var p1Doc = JsonDocument.Parse(await page1Resp.Content.ReadAsStringAsync()))
        {
            Assert.That(p1Doc.RootElement.GetProperty("items")[0].GetProperty("body").GetString(), Is.EqualTo("Tin 2"));
            nextBefore = p1Doc.RootElement.GetProperty("nextBefore").GetString()!;
        }

        var page2Resp = await SendAsync(HttpMethod.Get, $"/api/conversations/{conversationId}/messages?before={Uri.EscapeDataString(nextBefore)}&limit=1", landlord.Token);
        using (var p2Doc = JsonDocument.Parse(await page2Resp.Content.ReadAsStringAsync()))
        {
            Assert.That(p2Doc.RootElement.GetProperty("items")[0].GetProperty("body").GetString(), Is.EqualTo("Tin 1"));
            Assert.That(p2Doc.RootElement.GetProperty("nextBefore").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }
    }

    [Test]
    public async Task SendMessage_Expired30DayWindow_Returns409ListingNotAvailable()
    {
        var landlord = await RegisterUserAsync("landlord-30d@example.com", "Chủ Trọ", UserRole.Landlord);
        var student = await RegisterUserAsync("student-30d@ictu.edu.vn", "Sinh Viên", UserRole.Student);
        SeedRoom(landlord.UserId, "room-30d", ListingStatus.Available, DateTime.UtcNow);

        var startResp = await SendAsync(HttpMethod.Post, "/api/rooms/room-30d/conversations", student.Token);
        using var startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
        var conversationId = startDoc.RootElement.GetProperty("id").GetString()!;

        // Mark room Rented 31 days ago
        UpdateRoomStatusAndTimestamp("room-30d", ListingStatus.Rented, DateTime.UtcNow.AddDays(-31));

        var sendResp = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Xin hỏi lại ạ"));

        Assert.That(sendResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        using var errDoc = JsonDocument.Parse(await sendResp.Content.ReadAsStringAsync());
        Assert.That(errDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.ListingNotAvailable));
    }

    [Test]
    public async Task SendMessage_Exceeding30MessagesPerMinute_Returns429RateLimited()
    {
        var landlord = await RegisterUserAsync("landlord-rl@example.com", "Chủ Trọ RL", UserRole.Landlord);
        var student = await RegisterUserAsync("student-rl@ictu.edu.vn", "Sinh Viên RL", UserRole.Student);
        SeedRoom(landlord.UserId, "room-rl", ListingStatus.Available, DateTime.UtcNow);

        var startResp = await SendAsync(HttpMethod.Post, "/api/rooms/room-rl/conversations", student.Token);
        using var startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
        var conversationId = startDoc.RootElement.GetProperty("id").GetString()!;

        for (var i = 0; i < 30; i++)
        {
            var ok = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
                new SendMessageRequest(Guid.NewGuid().ToString("D"), $"Msg {i}"));
            Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        }

        var throttled = await SendJsonAsync(HttpMethod.Post, $"/api/conversations/{conversationId}/messages", student.Token,
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "Msg 31"));

        Assert.That(throttled.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        using var errDoc = JsonDocument.Parse(await throttled.Content.ReadAsStringAsync());
        Assert.That(errDoc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(ProblemCodes.RateLimited));
    }

    [Test]
    public async Task SendMessage_InvalidPayload_Returns400ValidationFailed()
    {
        var (_, studentToken, conversationId) = await SetupAvailableConversationAsync("val-msg");

        var invalidPayloads = new[]
        {
            new SendMessageRequest("not-a-uuid", "Xin chào"),
            new SendMessageRequest(Guid.NewGuid().ToString("D"), "   "),
            new SendMessageRequest(Guid.NewGuid().ToString("D"), new string('a', 2001))
        };

        foreach (var payload in invalidPayloads)
        {
            var resp = await SendJsonAsync(
                HttpMethod.Post,
                $"/api/conversations/{conversationId}/messages",
                studentToken,
                payload);
            await AssertProblemAsync(resp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
        }

        using var missingBodyReq = new HttpRequestMessage(HttpMethod.Post, $"/api/conversations/{conversationId}/messages");
        missingBodyReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", studentToken);
        missingBodyReq.Content = new StringContent(
            $$"""{"clientMessageId":"{{Guid.NewGuid():D}}"}""",
            System.Text.Encoding.UTF8,
            "application/json");
        var missingBodyResp = await _client.SendAsync(missingBodyReq);

        await AssertProblemAsync(missingBodyResp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed, expectErrorsKey: "body");
    }

    [TestCase("?before=not-valid-base64!", Description = "Malformed cursor")]
    [TestCase("?limit=0", Description = "Limit below 1")]
    [TestCase("?limit=51", Description = "Limit above 50")]
    public async Task GetConversationMessages_InvalidCursorOrLimit_Returns400ValidationFailed(string query)
    {
        var (_, studentToken, conversationId) = await SetupAvailableConversationAsync("val-page");

        var resp = await SendAsync(
            HttpMethod.Get,
            $"/api/conversations/{conversationId}/messages{query}",
            studentToken);

        await AssertProblemAsync(resp, HttpStatusCode.BadRequest, ProblemCodes.ValidationFailed);
    }

    private async Task<(string LandlordToken, string StudentToken, string ConversationId)> SetupAvailableConversationAsync(string suffix)
    {
        var landlord = await RegisterUserAsync($"landlord-{suffix}@example.com", $"Chủ Trọ {suffix}", UserRole.Landlord);
        var student = await RegisterUserAsync($"student-{suffix}@ictu.edu.vn", $"Sinh Viên {suffix}", UserRole.Student);
        var roomId = $"room-{suffix}";
        SeedRoom(landlord.UserId, roomId, ListingStatus.Available, DateTime.UtcNow);

        var startResp = await SendAsync(HttpMethod.Post, $"/api/rooms/{roomId}/conversations", student.Token);
        startResp.EnsureSuccessStatusCode();
        using var startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
        var conversationId = startDoc.RootElement.GetProperty("id").GetString()!;
        return (landlord.Token, student.Token, conversationId);
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedErrorCode,
        string? expectErrorsKey = null)
    {
        Assert.That(response.StatusCode, Is.EqualTo(expectedStatus));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.That(doc.RootElement.GetProperty("errorCode").GetString(), Is.EqualTo(expectedErrorCode));
        if (expectErrorsKey is not null)
        {
            Assert.That(
                doc.RootElement.GetProperty("errors").TryGetProperty(expectErrorsKey, out _),
                Is.True,
                $"Expected camelCase errors key '{expectErrorsKey}'.");
        }
    }

    private async Task<(string UserId, string Token)> RegisterUserAsync(string email, string fullName, UserRole role)
    {
        var resp = await _client.PostAsJsonAsync("/api/auth/register", new RegisterUserRequest(
            Email: email,
            Password: Password,
            FullName: fullName,
            Role: role.ToString(),
            PhoneNumber: role == UserRole.Landlord ? "0912345678" : null,
            AcceptedTerms: true,
            TermsVersion: "1.0"));
        resp.EnsureSuccessStatusCode();

        var verifyResp = await _client.PostAsJsonAsync("/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        verifyResp.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("accessToken").GetString()!;
        var userId = doc.RootElement.GetProperty("user").GetProperty("id").GetString()!;
        return (userId, token);
    }

    private async Task<string> SeedAdminAndGetTokenAsync(string email)
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
            using var lease = SqliteConnectionLease.Acquire(db);
            using var cmd = lease.CreateCommand();
            var hasher = scope.ServiceProvider.GetRequiredService<RoomToRentRadar.Ports.Outbound.ExternalServices.IPasswordHasherPort>();
            cmd.CommandText = """
                INSERT INTO Users (
                    Id, Email, NormalizedEmail, FullName, PasswordHash, Role, AuthProvider,
                    IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, Version
                ) VALUES (
                    @id, @email, @norm, 'Admin Chat', @hash, 'Admin', 'Local',
                    1, 0, @now, @now, 1
                );
                """;
            cmd.Parameters.AddWithValue("@id", "admin-" + Guid.NewGuid().ToString("N"));
            cmd.Parameters.AddWithValue("@email", email);
            cmd.Parameters.AddWithValue("@norm", email.Trim().ToLowerInvariant());
            cmd.Parameters.AddWithValue("@hash", hasher.HashPassword(Password));
            cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }

        var loginResp = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, Password));
        loginResp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("accessToken").GetString()!;
    }

    private void SeedRoom(string landlordId, string roomId, ListingStatus status, DateTime lastUpdatedAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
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
                @updated, @now, 1
            );
            """;
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@landlordId", landlordId);
        cmd.Parameters.AddWithValue("@title", $"Phòng {roomId} gần ICTU");
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@updated", lastUpdatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void UpdateRoomStatusAndTimestamp(string roomId, ListingStatus status, DateTime lastUpdatedAtUtc)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SqliteDbContext>();
        using var lease = SqliteConnectionLease.Acquire(db);
        using var cmd = lease.CreateCommand();
        cmd.CommandText = "UPDATE Rooms SET Status = @status, LastUpdatedAtUtc = @updated WHERE Id = @id;";
        cmd.Parameters.AddWithValue("@id", roomId);
        cmd.Parameters.AddWithValue("@status", status.ToString());
        cmd.Parameters.AddWithValue("@updated", lastUpdatedAtUtc.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await _client.SendAsync(req);
    }

    private async Task<HttpResponseMessage> SendJsonAsync<T>(HttpMethod method, string url, string token, T payload)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Content = JsonContent.Create(payload);
        return await _client.SendAsync(req);
    }
}
