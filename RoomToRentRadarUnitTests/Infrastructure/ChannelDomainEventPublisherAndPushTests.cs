using FirebaseAdmin.Messaging;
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
    public async Task FcmPushNotificationAdapter_MissingOrInvalidCredentials_ReturnsNonTransientFailureWithoutCrashing()
    {
        var message = new PushMessage("Title", "Body", NotificationType.NewListingMatch, NotificationTargetType.Room, "room-1");

        var missingAdapter = new FcmPushNotificationAdapter(new PushSettings { FirebaseCredentialsPath = null });
        var missingResult = await missingAdapter.SendAsync(["tok-1"], message);

        var tempInvalidCreds = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempInvalidCreds, "{not-valid-json");
            var invalidAdapter = new FcmPushNotificationAdapter(new PushSettings { FirebaseCredentialsPath = tempInvalidCreds });
            var invalidResult = await invalidAdapter.SendAsync(["tok-1"], message);

            Assert.Multiple(() =>
            {
                Assert.That(missingResult.SuccessCount, Is.EqualTo(0));
                Assert.That(missingResult.HasTransientFailure, Is.False);
                Assert.That(invalidResult.SuccessCount, Is.EqualTo(0));
                Assert.That(invalidResult.HasTransientFailure, Is.False);
            });
        }
        finally
        {
            File.Delete(tempInvalidCreds);
        }
    }

    [Test]
    public void FcmPushNotificationAdapter_BuildMulticastMessage_PopulatesTokensNotFidsAndMapsData()
    {
        var message = new PushMessage(
            "New room",
            "2,000,000 ₫/mo",
            NotificationType.NewListingMatch,
            NotificationTargetType.Room,
            "room-99");

        var multicast = FcmPushNotificationAdapter.BuildMulticastMessage(["tok-a", "tok-b"], message);

#pragma warning disable CS0618 // MulticastMessage.Tokens is required for FCM registration tokens (firebase-admin-dotnet#530).
        Assert.Multiple(() =>
        {
            Assert.That(multicast.Tokens, Is.EqualTo(new[] { "tok-a", "tok-b" }));
            Assert.That(multicast.Fids, Is.Null.Or.Empty);
            Assert.That(multicast.Notification.Title, Is.EqualTo("New room"));
            Assert.That(multicast.Notification.Body, Is.EqualTo("2,000,000 ₫/mo"));
            Assert.That(multicast.Data["type"], Is.EqualTo("NewListingMatch"));
            Assert.That(multicast.Data["targetType"], Is.EqualTo("Room"));
            Assert.That(multicast.Data["targetId"], Is.EqualTo("room-99"));
        });
#pragma warning restore CS0618
    }

    [Test]
    public async Task FcmPushNotificationAdapter_SendAsync_BatchesOver500AndClassifiesInvalidVsTransientErrors()
    {
        var tokens = Enumerable.Range(0, 501).Select(i => $"tok-{i}").ToArray();
        var batchSizes = new List<int>();
        var adapter = new FcmPushNotificationAdapter(
            new PushSettings(),
            (multicast, _) =>
            {
#pragma warning disable CS0618
                var batchTokens = multicast.Tokens;
#pragma warning restore CS0618
                batchSizes.Add(batchTokens?.Count ?? 0);
                if (batchTokens is not null && batchTokens.Count == 500)
                {
                    var outcomes = new List<FcmPushNotificationAdapter.FcmPerTokenOutcome>(500)
                    {
                        new(false, MessagingErrorCode.Unregistered),
                        new(false, MessagingErrorCode.InvalidArgument),
                        new(false, MessagingErrorCode.SenderIdMismatch),
                        new(false, MessagingErrorCode.Unavailable)
                    };
                    for (var i = 4; i < 500; i++)
                    {
                        outcomes.Add(new(true, null));
                    }

                    return Task.FromResult(new FcmPushNotificationAdapter.FcmBatchResult(496, outcomes));
                }

                return Task.FromResult(new FcmPushNotificationAdapter.FcmBatchResult(
                    1,
                    [new(true, null)]));
            });

        var message = new PushMessage("Title", "Body", NotificationType.NewListingMatch, NotificationTargetType.Room, "room-1");
        var result = await adapter.SendAsync(tokens, message);

        Assert.Multiple(() =>
        {
            Assert.That(batchSizes, Is.EqualTo(new[] { 500, 1 }));
            Assert.That(result.SuccessCount, Is.EqualTo(497));
            Assert.That(result.InvalidTokens, Is.EqualTo(new[] { "tok-0", "tok-1", "tok-2" }));
            Assert.That(result.HasTransientFailure, Is.True);
        });
    }
}
