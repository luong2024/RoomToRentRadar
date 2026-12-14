using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Auth;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Api;

[TestFixture]
public class NotificationsEndpointIntegrationTests
{
    private const string JwtSigningKey = "integration-test-signing-key-at-least-32-bytes-long!!";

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
            webHost.UseSetting("Push:UseMock", "true");
            webHost.UseSetting("Push:MatcherEnabled", "false");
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

    private async Task<(string UserId, string AccessToken)> RegisterAndGetAuthAsync(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterUserRequest(email, "StrongPass123", "Student User", "Student", null, "DTC225181", AcceptedTerms: true, TermsVersion: "1.0"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var verifyResp = await _client.PostAsJsonAsync(
            "/api/auth/verify-email",
            new VerifyEmailRequest(email, _emailCapture.GetRequiredOtp(email)));
        Assert.That(verifyResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var body = JsonDocument.Parse(await verifyResp.Content.ReadAsStringAsync());
        var root = body.RootElement;
        return (root.GetProperty("user").GetProperty("id").GetString()!, root.GetProperty("accessToken").GetString()!);
    }

    private static HttpRequestMessage AuthRequest(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (token is not null)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        return req;
    }

    [Test]
    public async Task AllNotificationEndpoints_Unauthenticated_Return401()
    {
        var id = Guid.NewGuid().ToString("D");
        await Assert.MultipleAsync(async () =>
        {
            Assert.That((await _client.PutAsJsonAsync($"/api/me/devices/{id}", new RegisterDeviceRequest("tok", DevicePlatform.Android))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await _client.DeleteAsync($"/api/me/devices/{id}")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await _client.GetAsync("/api/me/notifications")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That((await _client.PostAsJsonAsync("/api/me/notifications/read", new MarkNotificationsReadRequest(null, true))).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task DevicesEndpoints_RegisterRefreshDeleteAndValidation_WorkCorrectly()
    {
        var (_, token) = await RegisterAndGetAuthAsync("stu1@ictu.edu.vn");
        var installId = Guid.NewGuid().ToString("D");

        var put1 = await _client.SendAsync(AuthRequest(
            HttpMethod.Put, $"/api/me/devices/{installId}", token, new RegisterDeviceRequest("tok-1", DevicePlatform.Android)));
        Assert.That(put1.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var put2 = await _client.SendAsync(AuthRequest(
            HttpMethod.Put, $"/api/me/devices/{installId}", token, new RegisterDeviceRequest("tok-2", DevicePlatform.Android)));
        Assert.That(put2.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var badGuid = await _client.SendAsync(AuthRequest(
            HttpMethod.Put, "/api/me/devices/not-a-guid", token, new RegisterDeviceRequest("tok-2", DevicePlatform.Android)));
        Assert.That(badGuid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var del = await _client.SendAsync(AuthRequest(HttpMethod.Delete, $"/api/me/devices/{installId}", token));
        Assert.That(del.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // Idempotent second delete
        var del2 = await _client.SendAsync(AuthRequest(HttpMethod.Delete, $"/api/me/devices/{installId}", token));
        Assert.That(del2.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
    }

    [Test]
    public async Task NotificationsEndpoints_ListAndMarkRead_EnforceAntiIdorAndValidation()
    {
        var (user1Id, token1) = await RegisterAndGetAuthAsync("noti1@ictu.edu.vn");
        var (user2Id, token2) = await RegisterAndGetAuthAsync("noti2@ictu.edu.vn");

        using (var scope = _factory.Services.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<INotificationRepository>();
            var now = DateTime.UtcNow;
            await repo.AddAsync(Notification.Create("n-u1-1", user1Id, NotificationType.NewListingMatch, "T1", "B1", NotificationTargetType.Room, "r1", now.AddMinutes(-2)));
            await repo.AddAsync(Notification.Create("n-u1-2", user1Id, NotificationType.NewListingMatch, "T2", "B2", NotificationTargetType.Room, "r2", now));
            await repo.AddAsync(Notification.Create("n-u2-1", user2Id, NotificationType.NewListingMatch, "T3", "B3", NotificationTargetType.Room, "r3", now));
        }

        var listRes = await _client.SendAsync(AuthRequest(HttpMethod.Get, "/api/me/notifications?pageNumber=1&pageSize=20", token1));
        Assert.That(listRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var page = await listRes.Content.ReadFromJsonAsync<PagedNotifications>(new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        });
        Assert.Multiple(() =>
        {
            Assert.That(page!.TotalCount, Is.EqualTo(2));
            Assert.That(page.UnreadCount, Is.EqualTo(2));
            Assert.That(page.Items.Select(x => x.Id), Is.EqualTo(new[] { "n-u1-2", "n-u1-1" }));
        });

        // Anti-IDOR: user2 cannot mark user1's notification read
        var crossMark = await _client.SendAsync(AuthRequest(
            HttpMethod.Post, "/api/me/notifications/read", token2, new MarkNotificationsReadRequest(["n-u1-1"], false)));
        Assert.That(crossMark.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // user1 marks one read, then all read
        var markOne = await _client.SendAsync(AuthRequest(
            HttpMethod.Post, "/api/me/notifications/read", token1, new MarkNotificationsReadRequest(["n-u1-1"], false)));
        Assert.That(markOne.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var afterOne = await (await _client.SendAsync(AuthRequest(HttpMethod.Get, "/api/me/notifications", token1)))
            .Content.ReadFromJsonAsync<PagedNotifications>(new JsonSerializerOptions(JsonSerializerDefaults.Web)
            {
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
            });
        Assert.That(afterOne!.UnreadCount, Is.EqualTo(1));

        var markAll = await _client.SendAsync(AuthRequest(
            HttpMethod.Post, "/api/me/notifications/read", token1, new MarkNotificationsReadRequest(null, true)));
        Assert.That(markAll.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var invalidRead = await _client.SendAsync(AuthRequest(
            HttpMethod.Post, "/api/me/notifications/read", token1, new MarkNotificationsReadRequest(null, false)));
        Assert.That(invalidRead.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public void Startup_ProductionWithMockPushOrMissingCredentials_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
        {
            using var prodFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
            {
                webHost.UseEnvironment("Production");
                webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
                webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
                webHost.UseSetting("Routing:OpenRouteServiceApiKey", "dummy-key");
                webHost.UseSetting("Push:UseMock", "true");
            });
            prodFactory.CreateClient();
        });
        Assert.That(ex!.Message, Does.Contain("Mock push"));

        var exMissingCreds = Assert.Throws<InvalidOperationException>(() =>
        {
            using var prodFactory = new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
            {
                webHost.UseEnvironment("Production");
                webHost.UseSetting("Sqlite:ConnectionString", "Data Source=:memory:");
                webHost.UseSetting("Jwt:SigningKey", JwtSigningKey);
                webHost.UseSetting("Routing:OpenRouteServiceApiKey", "dummy-key");
                webHost.UseSetting("Push:UseMock", "false");
                webHost.UseSetting("Push:FirebaseCredentialsPath", "");
            });
            prodFactory.CreateClient();
        });
        Assert.That(exMissingCreds!.Message, Does.Contain("FirebaseCredentialsPath"));
    }
}
