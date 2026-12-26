using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.UseCases.Notifications;
using RoomToRentRadar.Adapters.Outbound.Persistence.CosmosDb.Repositories;

namespace RoomToRentRadar.IntegrationTests;

[TestFixture]
public class NotificationsIntegrationTests
{
    [TestCase(null, HttpStatusCode.BadRequest)]
    [TestCase(-1L, HttpStatusCode.BadRequest)]
    [TestCase(0L, HttpStatusCode.Conflict)]
    public async Task DeviceRegistration_WhenPostCompletesAfterDelete_RejectsStaleOrMissingVersion(
        long? expectedVersion, HttpStatusCode expectedStatus)
    {
        var paused = new PausedRegisterUseCase(new RegisterPushDeviceUseCase(new CosmosPushDeviceRepository(_factory.CosmosDb)));
        using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRegisterPushDeviceUseCase>();
            services.AddSingleton<IRegisterPushDeviceUseCase>(paused);
        }));
        _client.Dispose();
        _client = factory.CreateClient();
        var bearer = await RegisterAndLoginStudentAsync("late.post@ictu.edu.vn");
        const string deviceToken = "late-device-token";
        var initialVersion = await ReadOwnershipVersionAsync(bearer, deviceToken);
        Assert.That(initialVersion, Is.Zero);
        using var staleRequest = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/notifications/devices", bearer,
            new RegisterPushDeviceRequest(deviceToken, PushPlatform.Android, "Pixel", expectedVersion));
        var stalePost = _client.SendAsync(staleRequest);
        try
        {
            await paused.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var delete = CreateAuthorizedRequest(HttpMethod.Delete, $"/api/v1/notifications/devices?token={deviceToken}", bearer);
            using var deleted = await _client.SendAsync(delete);
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }
        finally
        {
            paused.Release.TrySetResult();
        }
        using var rejected = await stalePost.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(rejected.StatusCode, Is.EqualTo(expectedStatus));
        using var settingsRequest = CreateAuthorizedRequest(HttpMethod.Get, "/api/v1/notifications/settings", bearer);
        using var settingsResponse = await _client.SendAsync(settingsRequest);
        var settings = await settingsResponse.Content.ReadFromJsonAsync<UserNotificationSettingsDto>();
        Assert.That(settings!.ActiveDeviceCount, Is.Zero);

        var freshVersion = await ReadOwnershipVersionAsync(bearer, deviceToken);
        Assert.That(freshVersion, Is.GreaterThan(initialVersion));
        using var freshRequest = CreateAuthorizedJsonRequest(HttpMethod.Post, "/api/v1/notifications/devices", bearer,
            new RegisterPushDeviceRequest(deviceToken, PushPlatform.Android, "Pixel", freshVersion));
        using var freshResponse = await _client.SendAsync(freshRequest);
        Assert.That(freshResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await freshResponse.Content.ReadFromJsonAsync<PushDeviceDto>())!.IsActive, Is.True);
    }

    private async Task<long> ReadOwnershipVersionAsync(string bearer, string deviceToken)
    {
        using var request = CreateAuthorizedRequest(HttpMethod.Get,
            $"/api/v1/notifications/devices/version?token={Uri.EscapeDataString(deviceToken)}", bearer);
        using var response = await _client.SendAsync(request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<PushDeviceOwnershipVersionDto>())!.OwnershipVersion;
    }

    private sealed class PausedRegisterUseCase(IRegisterPushDeviceUseCase inner) : IRegisterPushDeviceUseCase
    {
        private int _calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<PushDeviceDto> ExecuteAsync(Guid userId, RegisterPushDeviceCommand command, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                Started.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return await inner.ExecuteAsync(userId, command, cancellationToken);
        }
    }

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
            new RegisterPushDeviceRequest("device-token-001", PushPlatform.Android, "Pixel 8", 0L));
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
