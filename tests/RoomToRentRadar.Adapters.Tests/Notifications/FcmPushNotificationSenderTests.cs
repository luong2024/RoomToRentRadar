using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Notifications;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Tests.Notifications;

[TestFixture]
public class FcmPushNotificationSenderTests
{
    private static readonly PushDeviceRegistration SampleDevice =
        PushDeviceRegistration.Create(Guid.NewGuid(), "real-fcm-token-123", PushPlatform.Android, "Pixel");

    private static readonly PushNotificationMessage SampleMessage =
        new("New room", "Cozy room near ICTU", "room-1", Guid.NewGuid(), new Dictionary<string, string>());

    [Test]
    public async Task SendAsync_WhenFcmReturnsUnregisteredError_ShouldMarkInvalidTokenTrue()
    {
        const string fcmUnregisteredJson = """
        {
          "error": {
            "code": 404,
            "message": "Requested entity was not found.",
            "status": "NOT_FOUND",
            "details": [
              {
                "@type": "type.googleapis.com/google.firebase.fcm.v1.FcmError",
                "errorCode": "UNREGISTERED"
              }
            ]
          }
        }
        """;

        var sender = CreateSender(HttpStatusCode.NotFound, fcmUnregisteredJson);
        var result = await sender.SendAsync(SampleDevice, SampleMessage);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(PushDeliveryStatus.Failed));
            Assert.That(result.IsInvalidToken, Is.True);
        });
    }

    [Test]
    public async Task SendAsync_WhenFcmReturnsBadRequestOnMessageToken_ShouldMarkInvalidTokenTrue()
    {
        const string badTokenJson = """
        {
          "error": {
            "code": 400,
            "message": "Invalid argument",
            "status": "INVALID_ARGUMENT",
            "details": [
              {
                "@type": "type.googleapis.com/google.rpc.BadRequest",
                "fieldViolations": [
                  { "field": "message.token", "description": "Invalid registration token." }
                ]
              }
            ]
          }
        }
        """;

        var sender = CreateSender(HttpStatusCode.BadRequest, badTokenJson);
        var result = await sender.SendAsync(SampleDevice, SampleMessage);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(PushDeliveryStatus.Failed));
            Assert.That(result.IsInvalidToken, Is.True);
        });
    }

    [Test]
    public async Task SendAsync_WhenHttp404IsWrongProjectOrEndpoint_ShouldNotMarkInvalidToken()
    {
        const string wrongProjectJson = """
        {
          "error": {
            "code": 404,
            "message": "Project 'wrong-project-id' not found.",
            "status": "NOT_FOUND"
          }
        }
        """;

        var sender = CreateSender(HttpStatusCode.NotFound, wrongProjectJson);
        var result = await sender.SendAsync(SampleDevice, SampleMessage);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(PushDeliveryStatus.Failed));
            Assert.That(result.IsInvalidToken, Is.False);
        });
    }

    [Test]
    public async Task FcmAccessTokenProvider_WithServiceAccountJson_ShouldSignJwtExchangeAndCacheToken()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var privateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
        var tempPath = Path.Combine(Path.GetTempPath(), $"fcm-sa-test-{Guid.NewGuid():N}.json");
        try
        {
            var serviceAccountJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                project_id = "ictu-radar-test",
                client_email = "firebase-adminsdk@ictu-radar-test.iam.gserviceaccount.com",
                private_key = privateKeyPem,
                token_uri = "https://oauth2.googleapis.com/token"
            });
            await File.WriteAllTextAsync(tempPath, serviceAccountJson);

            var callCount = 0;
            var handler = new CountingHttpMessageHandler(() =>
            {
                callCount++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"access_token":"ya29.minted-token","expires_in":3600}""", Encoding.UTF8, "application/json")
                };
            });

            using var httpClient = new HttpClient(handler);
            using var provider = new FcmAccessTokenProvider(
                httpClient,
                Options.Create(new PushNotificationsOptions { FcmServiceAccountJsonPath = tempPath }),
                NullLogger<FcmAccessTokenProvider>.Instance);

            var first = await provider.GetCredentialsAsync();
            var second = await provider.GetCredentialsAsync();

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.Not.Null);
                Assert.That(first!.ProjectId, Is.EqualTo("ictu-radar-test"));
                Assert.That(first.AccessToken, Is.EqualTo("ya29.minted-token"));
                Assert.That(second!.AccessToken, Is.EqualTo("ya29.minted-token"));
                Assert.That(callCount, Is.EqualTo(1), "Second call should hit in-memory token cache.");
            });
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    private sealed class CountingHttpMessageHandler(Func<HttpResponseMessage> factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(factory());
    }

    [Test]
    public async Task SendAsync_WhenInvalidArgumentIsPayloadError_ShouldNotMarkInvalidToken()
    {
        const string payloadErrorJson = """
        {
          "error": {
            "code": 400,
            "message": "Invalid payload field",
            "status": "INVALID_ARGUMENT",
            "details": [
              {
                "@type": "type.googleapis.com/google.rpc.BadRequest",
                "fieldViolations": [
                  { "field": "message.data", "description": "Data values must be strings." }
                ]
              }
            ]
          }
        }
        """;

        var sender = CreateSender(HttpStatusCode.BadRequest, payloadErrorJson);
        var result = await sender.SendAsync(SampleDevice, SampleMessage);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(PushDeliveryStatus.Failed));
            Assert.That(result.IsInvalidToken, Is.False);
        });
    }

    private static FcmPushNotificationSender CreateSender(HttpStatusCode statusCode, string responseBody)
    {
        var handler = new StubHttpMessageHandler(statusCode, responseBody);
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://fcm.googleapis.com/")
        };

        var options = Options.Create(new PushNotificationsOptions
        {
            Provider = "Fcm",
            FcmProjectId = "test-project",
            FcmAccessToken = "test-bearer-token"
        });

        return new FcmPushNotificationSender(httpClient, options, NullLogger<FcmPushNotificationSender>.Instance);
    }

    private sealed class StubHttpMessageHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
