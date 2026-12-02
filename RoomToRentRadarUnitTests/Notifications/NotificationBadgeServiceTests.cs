using System.Net;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Ports.Contracts.Responses.Notifications;
using RoomToRentRadar.Services.Navigation.Core;
using RoomToRentRadar.Services.Notifications.Core;

namespace RoomToRentRadarUnitTests.Notifications;

[TestFixture]
public class NotificationBadgeServiceTests
{
    private INotificationGateway _gateway = null!;
    private IAppSession _appSession = null!;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<INotificationGateway>();
        _appSession = Substitute.For<IAppSession>();
    }

    [Test]
    public async Task RefreshUnreadCountAsync_SignedIn_UpdatesCountAndRaisesEvent()
    {
        _appSession.CurrentRole.Returns("Student");
        _gateway.ListMyNotificationsAsync(1, 1, Arg.Any<CancellationToken>())
            .Returns(new PagedNotifications([], TotalCount: 7, PageNumber: 1, PageSize: 1, UnreadCount: 4));

        var service = new NotificationBadgeService(_gateway, _appSession);
        var raised = 0;
        service.UnreadCountChanged += (_, _) => raised++;

        await service.RefreshUnreadCountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.UnreadCount, Is.EqualTo(4));
            Assert.That(service.HasUnread, Is.True);
            Assert.That(raised, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task RefreshUnreadCountAsync_Guest_ResetsToZeroWithoutCallingGateway()
    {
        _appSession.CurrentRole.Returns((string?)null);
        var service = new NotificationBadgeService(_gateway, _appSession);
        service.SetUnreadCount(3);

        await service.RefreshUnreadCountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.UnreadCount, Is.EqualTo(0));
            Assert.That(service.HasUnread, Is.False);
        });
        await _gateway.DidNotReceiveWithAnyArgs().ListMyNotificationsAsync(default, default, default);
    }

    [Test]
    public async Task RefreshUnreadCountAsync_NetworkError_KeepsPreviousCountWithoutThrowing()
    {
        _appSession.CurrentRole.Returns("Student");
        _gateway.ListMyNotificationsAsync(1, 1, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("offline", (HttpStatusCode)0, ApiErrorCodes.NetworkError, innerException: new HttpRequestException()));

        var service = new NotificationBadgeService(_gateway, _appSession);
        service.SetUnreadCount(2);

        await service.RefreshUnreadCountAsync();

        Assert.That(service.UnreadCount, Is.EqualTo(2));
    }

    [Test]
    public void DecrementAndClear_NeverGoBelowZero()
    {
        var service = new NotificationBadgeService(_gateway, _appSession);
        service.SetUnreadCount(2);

        service.DecrementUnreadCount();
        Assert.That(service.UnreadCount, Is.EqualTo(1));

        service.DecrementUnreadCount();
        Assert.That(service.UnreadCount, Is.EqualTo(0));

        service.DecrementUnreadCount();
        Assert.That(service.UnreadCount, Is.EqualTo(0));

        service.SetUnreadCount(5);
        service.Clear();
        Assert.That(service.UnreadCount, Is.EqualTo(0));
    }

    [Test]
    public async Task RefreshUnreadCountAsync_RaisesUnreadCountChangedOnCapturedSynchronizationContext()
    {
        _appSession.CurrentRole.Returns("Student");
        _gateway.ListMyNotificationsAsync(1, 1, Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await Task.Delay(10).ConfigureAwait(false);
                return new PagedNotifications([], TotalCount: 3, PageNumber: 1, PageSize: 1, UnreadCount: 3);
            });

        var trackingContext = new TrackingSynchronizationContext();
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(trackingContext);
        try
        {
            var service = new NotificationBadgeService(_gateway, _appSession);
            var postedOnExpectedContext = false;
            service.UnreadCountChanged += (_, _) =>
                postedOnExpectedContext = ReferenceEquals(SynchronizationContext.Current, trackingContext);

            await service.RefreshUnreadCountAsync();

            Assert.Multiple(() =>
            {
                Assert.That(trackingContext.PostCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(postedOnExpectedContext, Is.True);
            });
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private sealed class TrackingSynchronizationContext : SynchronizationContext
    {
        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            PostCount++;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var prev = Current;
                SetSynchronizationContext(this);
                try
                {
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(prev);
                }
            });
        }
    }
}
