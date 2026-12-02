using System.Net;
using System.Net.Http.Json;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;

namespace RoomToRentRadarUnitTests.ClientAdapters;

[TestFixture]
public class HttpNotificationGatewayTests
{
    [Test]
    public async Task AllOperations_CallExpectedEndpointsAndDeserializeResponses()
    {
        var installId = Guid.NewGuid();
        var dto = new NotificationDto(
            "n1", NotificationType.NewListingMatch, "Title", "Body",
            NotificationTargetType.Room, "room-1", false, DateTime.UtcNow);
        var paged = new PagedNotifications([dto], TotalCount: 1, PageNumber: 1, PageSize: 20, UnreadCount: 1);

        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.Method == HttpMethod.Put && req.RequestUri!.AbsolutePath == $"/api/me/devices/{installId:D}")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri!.AbsolutePath == $"/api/me/devices/{installId:D}")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            if (req.Method == HttpMethod.Get && req.RequestUri!.AbsolutePath == "/api/me/notifications")
            {
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(paged) };
            }

            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath == "/api/me/notifications/read")
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var gateway = new HttpNotificationGateway(client);

        await gateway.RegisterDeviceAsync(installId, new RegisterDeviceRequest("tok-1", DevicePlatform.Android));
        var list = await gateway.ListMyNotificationsAsync(1, 20);
        await gateway.MarkNotificationsReadAsync(new MarkNotificationsReadRequest(["n1"], false));
        await gateway.UnregisterDeviceAsync(installId);

        Assert.Multiple(() =>
        {
            Assert.That(list.TotalCount, Is.EqualTo(1));
            Assert.That(list.UnreadCount, Is.EqualTo(1));
            Assert.That(list.Items[0].Id, Is.EqualTo("n1"));
            Assert.That(handler.Requests, Has.Count.EqualTo(4));
        });
    }

    [Test]
    public async Task MarkRead_BadRequest_ThrowsApiExceptionWithErrorCode()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(new { title = "Validation Error", status = 400, errorCode = "VALIDATION_FAILED" })
        });
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:5000") };
        var gateway = new HttpNotificationGateway(client);

        await Assert.ThatAsync(
            async () => await gateway.MarkNotificationsReadAsync(new MarkNotificationsReadRequest(null, false)),
            Throws.TypeOf<ApiException>().With.Property(nameof(ApiException.ErrorCode)).EqualTo("VALIDATION_FAILED"));
    }
}
