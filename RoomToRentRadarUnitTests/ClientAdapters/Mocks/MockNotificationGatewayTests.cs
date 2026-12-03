using RoomToRentRadar.Client.Adapters.Mocks;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Notifications;

namespace RoomToRentRadarUnitTests.ClientAdapters.Mocks;

[TestFixture]
public class MockNotificationGatewayTests
{
    [Test]
    public async Task RegisterUnregisterListAndMarkRead_BehaveDeterministically()
    {
        var gateway = new MockNotificationGateway();
        var installId = Guid.NewGuid();

        await gateway.RegisterDeviceAsync(installId, new RegisterDeviceRequest("tok-1", DevicePlatform.Android));

        var before = await gateway.ListMyNotificationsAsync();
        Assert.That(before.TotalCount, Is.EqualTo(1));
        Assert.That(before.UnreadCount, Is.EqualTo(1));

        await gateway.MarkNotificationsReadAsync(new MarkNotificationsReadRequest(null, All: true));
        var after = await gateway.ListMyNotificationsAsync();
        Assert.That(after.UnreadCount, Is.EqualTo(0));

        await gateway.UnregisterDeviceAsync(installId);
    }
}
