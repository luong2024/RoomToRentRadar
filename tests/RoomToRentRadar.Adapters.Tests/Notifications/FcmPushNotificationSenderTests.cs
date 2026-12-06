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
