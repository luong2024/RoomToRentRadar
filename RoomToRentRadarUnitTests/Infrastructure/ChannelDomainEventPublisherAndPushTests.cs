using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Events;
using RoomToRentRadar.Infrastructure.Adapters.Events;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Push;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class ChannelDomainEventPublisherAndPushTests
{
    [Test]
    public async Task ChannelDomainEventPublisher_PublishesAndReadsListingPublished()
    {
        var publisher = new ChannelDomainEventPublisher();
        var evt = new ListingPublished("room-1", new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc));

        await publisher.PublishListingPublishedAsync(evt);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        ListingPublished? received = null;
        await foreach (var item in publisher.ReadAllListingPublishedAsync(cts.Token))
        {
            received = item;
            break;
        }

        Assert.That(received, Is.EqualTo(evt));
    }

    [Test]
    public async Task MockPushNotificationAdapter_ReturnsSuccessForAllTokens()
    {
        var adapter = new MockPushNotificationAdapter();
        var message = new PushMessage("Title", "Body", NotificationType.NewListingMatch, NotificationTargetType.Room, "room-1");

        var result = await adapter.SendAsync(["tok-1", "tok-2"], message);

        Assert.Multiple(() =>
        {
            Assert.That(result.SuccessCount, Is.EqualTo(2));
            Assert.That(result.InvalidTokens, Is.Empty);
            Assert.That(result.HasTransientFailure, Is.False);
        });
    }

    [Test]
    public async Task FcmPushNotificationAdapter_WithoutValidCredentials_ReturnsTransientFailureWithoutCrashing()
    {
        var adapter = new FcmPushNotificationAdapter(new PushSettings { FirebaseCredentialsPath = null });
        var message = new PushMessage("Title", "Body", NotificationType.NewListingMatch, NotificationTargetType.Room, "room-1");

        var result = await adapter.SendAsync(["tok-1"], message);

        Assert.Multiple(() =>
        {
            Assert.That(result.SuccessCount, Is.EqualTo(0));
            Assert.That(result.HasTransientFailure, Is.True);
        });
    }
}
