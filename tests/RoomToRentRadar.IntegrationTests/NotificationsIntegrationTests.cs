using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class NotificationsIntegrationTests
{
    private AuthWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        Environment.SetEnvironmentVariable("CosmosDb__AccountEndpoint", "in-memory");
        Environment.SetEnvironmentVariable("CosmosDb__DatabaseName", "IntegrationTestDb");
        Environment.SetEnvironmentVariable("PushNotifications__BackgroundWorkerEnabled", "false");

        _factory = new AuthWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task NotificationEndpoints_WithoutAuthToken_ShouldReturn401Unauthorized()
    {
        var getSettings = await _client.GetAsync("/api/v1/notifications/settings");
        var putSettings = await _client.PutAsJsonAsync("/api/v1/notifications/settings", new UpdateNotificationSettingsRequest(false));
        var postDevice = await _client.PostAsJsonAsync("/api/v1/notifications/devices", new RegisterPushDeviceRequest("tok-1", PushPlatform.Android));
        var getAlerts = await _client.GetAsync("/api/v1/notifications/alerts");

        Assert.Multiple(() =>
        {
            Assert.That(getSettings.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(putSettings.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(postDevice.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
            Assert.That(getAlerts.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        });
    }

    [Test]
    public async Task DeviceRegistrationAndSettingsFlow_ShouldPersistAndRestrictAdminDispatch()
    {
        var token = await RegisterAndLoginStudentAsync("student.notify@ictu.edu.vn");

        // 1. Register push device
        using var registerReq = CreateAuthorizedJsonRequest(
            HttpMethod.Post,
            "/api/v1/notifications/devices",
            token,
            new RegisterPushDeviceRequest("device-token-001", PushPlatform.Android, "Pixel 8"));
        var registerRes = await _client.SendAsync(registerReq);
        Assert.That(registerRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var registered = await registerRes.Content.ReadFromJsonAsync<PushDeviceDto>();
        Assert.That(registered, Is.Not.Null);
        Assert.That(registered!.IsActive, Is.True);

        // 2. Get settings -> default pushEnabled=true, activeDeviceCount=1
        using var getSettingsReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/notifications/settings", token);
        var getSettingsRes = await _client.SendAsync(getSettingsReq);
        Assert.That(getSettingsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var settings = await getSettingsRes.Content.ReadFromJsonAsync<UserNotificationSettingsDto>();
        Assert.Multiple(() =>
        {
            Assert.That(settings, Is.Not.Null);
            Assert.That(settings!.PushEnabled, Is.True);
            Assert.That(settings.ActiveDeviceCount, Is.EqualTo(1));
        });

        // 3. Disable global push notifications
        using var putSettingsReq = CreateAuthorizedJsonRequest(
            HttpMethod.Put,
            "/api/v1/notifications/settings",
            token,
            new UpdateNotificationSettingsRequest(false));
        var putSettingsRes = await _client.SendAsync(putSettingsReq);
        Assert.That(putSettingsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var updatedSettings = await putSettingsRes.Content.ReadFromJsonAsync<UserNotificationSettingsDto>();
        Assert.That(updatedSettings!.PushEnabled, Is.False);

        // 4. Get recent alert history (empty initially)
        using var getAlertsReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/notifications/alerts", token);
        var getAlertsRes = await _client.SendAsync(getAlertsReq);
        Assert.That(getAlertsRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var alerts = await getAlertsRes.Content.ReadFromJsonAsync<AlertHistoryListResultDto>();
        Assert.That(alerts!.TotalCount, Is.EqualTo(0));

        // 5. Unregister device -> activeDeviceCount becomes 0
        using var delDeviceReq = CreateAuthorizedRequest(
            HttpMethod.Delete,
            "/api/v1/notifications/devices?token=device-token-001",
            token);
        var delDeviceRes = await _client.SendAsync(delDeviceReq);
        Assert.That(delDeviceRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        using var getSettingsAfterReq = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/notifications/settings", token);
        var getSettingsAfterRes = await _client.SendAsync(getSettingsAfterReq);
        var settingsAfter = await getSettingsAfterRes.Content.ReadFromJsonAsync<UserNotificationSettingsDto>();
        Assert.That(settingsAfter!.ActiveDeviceCount, Is.EqualTo(0));

        // 6. Student cannot call admin-only manual dispatch endpoint
        using var dispatchReq = CreateAuthorizedRequest(HttpMethod.Post, "/api/v1/notifications/dispatch/room-1", token);
        var dispatchRes = await _client.SendAsync(dispatchReq);
        Assert.That(dispatchRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    private async Task<string> RegisterAndLoginStudentAsync(string email)
    {
        var register = await _client.PostAsJsonAsync(
            "/api/v1/auth/register",
            new RegisterUserRequest(email, "StrongPass123!", "STUDENT"));
        Assert.That(register.StatusCode, Is.EqualTo(HttpStatusCode.Created));

        var login = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginWithEmailRequest(email, "StrongPass123!"));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var payload = await login.Content.ReadFromJsonAsync<AuthSessionResponse>();
        Assert.That(payload?.AccessToken, Is.Not.Null.And.Not.Empty);
        return payload!.AccessToken;
    }

    private static HttpRequestMessage CreateAuthorizedRequest(HttpMethod method, string url, string bearerToken)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return req;
    }

    private static HttpRequestMessage CreateAuthorizedJsonRequest<T>(HttpMethod method, string url, string bearerToken, T body)
    {
        var req = CreateAuthorizedRequest(method, url, bearerToken);
        req.Content = JsonContent.Create(body);
        return req;
    }
}
