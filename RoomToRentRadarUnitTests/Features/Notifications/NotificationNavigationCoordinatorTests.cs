using Moq;
using RoomToRentRadar.Core.Constants;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Services.Notifications;

namespace RoomToRentRadarUnitTests.Features.Notifications;

[TestFixture]
public sealed class NotificationNavigationCoordinatorTests
{
    [SetUp]
    public void SetUp()
    {
        NotificationNavigationCoordinator.ClearEarlyLaunchRoomIdForTesting();
    }

    [TearDown]
    public void TearDown()
    {
        NotificationNavigationCoordinator.ClearEarlyLaunchRoomIdForTesting();
    }

    [Test]
    public async Task ColdStart_WhenShellNotReadyOrInitialNavigationThrows_PreservesPendingRoomIdUntilShellReadyAndNavigationSucceeds()
    {
        var isShellReady = false;
        var shouldThrowFirstNavigation = true;
        var navigationCalls = 0;

        var nav = new Mock<INavigationService>();
        nav.Setup(x => x.GoToAsync(AppRoutes.RoomDetail, It.IsAny<IDictionary<string, object>>()))
            .Returns((string _, IDictionary<string, object> _) =>
            {
                navigationCalls++;
                if (shouldThrowFirstNavigation)
                {
                    shouldThrowFirstNavigation = false;
                    return Task.FromException(new InvalidOperationException("Shell visual tree still initializing"));
                }

                return Task.CompletedTask;
            });

        var coordinator = new NotificationNavigationCoordinator(
            nav.Object,
            isShellReadyPredicate: () => isShellReady,
            mainThreadDispatcher: action => action());

        // 1. Cold start: MainActivity.OnCreate receives roomId before Window/Shell is ready.
        coordinator.EnqueueRoomNavigation("room-cold-101");
        var initialAttempt = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(initialAttempt, Is.False);
            Assert.That(coordinator.PendingRoomId, Is.EqualTo("room-cold-101"));
            Assert.That(navigationCalls, Is.EqualTo(0));
        });

        // 2. Window activates and Shell becomes ready, but first navigation attempt hits a startup transition error.
        coordinator.MarkNavigationReady();
        isShellReady = true;
        var failedAttempt = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(failedAttempt, Is.False);
            Assert.That(coordinator.PendingRoomId, Is.EqualTo("room-cold-101"),
                "Pending roomId must NOT be cleared when navigation fails.");
            Assert.That(navigationCalls, Is.EqualTo(1));
        });

        // 3. Subsequent retry succeeds and clears pending roomId.
        var succeededAttempt = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(succeededAttempt, Is.True);
            Assert.That(coordinator.PendingRoomId, Is.Null);
            Assert.That(navigationCalls, Is.EqualTo(2));
        });

        nav.Verify(
            x => x.GoToAsync(
                AppRoutes.RoomDetail,
                It.Is<IDictionary<string, object>>(d =>
                    d.ContainsKey("id") && (string)d["id"] == "room-cold-101" &&
                    d.ContainsKey("roomId") && (string)d["roomId"] == "room-cold-101")),
            Times.Exactly(2));
    }

    [Test]
    public async Task BackgroundResume_WhenIntentArrivesWhileWindowStopped_NavigatesExactlyOnceUponWindowResume()
    {
        var isShellReady = true;
        var navStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseNav = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var nav = new Mock<INavigationService>();
        nav.Setup(x => x.GoToAsync(AppRoutes.RoomDetail, It.IsAny<IDictionary<string, object>>()))
            .Returns(async () =>
            {
                navStarted.TrySetResult();
                await releaseNav.Task;
            });

        var coordinator = new NotificationNavigationCoordinator(
            nav.Object,
            isShellReadyPredicate: () => isShellReady,
            mainThreadDispatcher: action => action());

        // App was previously active, then moved to background (Window.Stopped).
        coordinator.MarkNavigationReady();
        coordinator.MarkNavigationNotReady();

        // User taps notification while app is backgrounded -> OnNewIntent fires before Window.Resumed/Activated.
        coordinator.EnqueueRoomNavigation("room-bg-202");
        var whileStopped = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(whileStopped, Is.False);
            Assert.That(coordinator.PendingRoomId, Is.EqualTo("room-bg-202"));
        });
        nav.Verify(x => x.GoToAsync(It.IsAny<string>(), It.IsAny<IDictionary<string, object>>()), Times.Never);

        // Window.Resumed and Window.Activated fire back-to-back as app returns to foreground.
        coordinator.MarkNavigationReady();
        var resumeDrain = coordinator.TryProcessPendingNavigationAsync();
        await navStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var activatedDrain = coordinator.TryProcessPendingNavigationAsync();

        releaseNav.TrySetResult();
        var results = await Task.WhenAll(resumeDrain, activatedDrain);

        Assert.Multiple(() =>
        {
            Assert.That(results.Count(x => x), Is.EqualTo(1));
            Assert.That(coordinator.PendingRoomId, Is.Null);
        });
        nav.Verify(
            x => x.GoToAsync(
                AppRoutes.RoomDetail,
                It.Is<IDictionary<string, object>>(d =>
                    d.ContainsKey("id") && (string)d["id"] == "room-bg-202" &&
                    d.ContainsKey("roomId") && (string)d["roomId"] == "room-bg-202")),
            Times.Once);
    }

    [Test]
    public async Task ForegroundOpen_WhenWindowAndShellAlreadyReady_NavigatesImmediatelyAndClearsPendingRoomId()
    {
        var nav = new Mock<INavigationService>();
        nav.Setup(x => x.GoToAsync(AppRoutes.RoomDetail, It.IsAny<IDictionary<string, object>>()))
            .Returns(Task.CompletedTask);

        var coordinator = new NotificationNavigationCoordinator(
            nav.Object,
            isShellReadyPredicate: () => true,
            mainThreadDispatcher: action => action());
        coordinator.MarkNavigationReady();

        coordinator.EnqueueRoomNavigation("  room-fg-303  ");
        var first = await coordinator.TryProcessPendingNavigationAsync();
        var second = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(second, Is.False);
            Assert.That(coordinator.PendingRoomId, Is.Null);
        });

        nav.Verify(
            x => x.GoToAsync(
                AppRoutes.RoomDetail,
                It.Is<IDictionary<string, object>>(d =>
                    d.ContainsKey("id") && (string)d["id"] == "room-fg-303" &&
                    d.ContainsKey("roomId") && (string)d["roomId"] == "room-fg-303")),
            Times.Once);
    }

    [Test]
    public async Task EarlyLaunchBuffer_WhenIntentCapturedBeforeCoordinatorConstructed_AdoptsPendingRoomIdAndNavigatesWhenReady()
    {
        // Simulate MainActivity.OnCreate receiving intent before DI coordinator was resolved.
        NotificationNavigationCoordinator.CaptureEarlyLaunchRoomId("room-early-404");

        var nav = new Mock<INavigationService>();
        nav.Setup(x => x.GoToAsync(AppRoutes.RoomDetail, It.IsAny<IDictionary<string, object>>()))
            .Returns(Task.CompletedTask);

        var coordinator = new NotificationNavigationCoordinator(
            nav.Object,
            isShellReadyPredicate: () => true,
            mainThreadDispatcher: action => action());

        Assert.That(coordinator.PendingRoomId, Is.EqualTo("room-early-404"));

        coordinator.MarkNavigationReady();
        var navigated = await coordinator.TryProcessPendingNavigationAsync();

        Assert.Multiple(() =>
        {
            Assert.That(navigated, Is.True);
            Assert.That(coordinator.PendingRoomId, Is.Null);
        });

        nav.Verify(
            x => x.GoToAsync(
                AppRoutes.RoomDetail,
                It.Is<IDictionary<string, object>>(d => (string)d["id"] == "room-early-404")),
            Times.Once);
    }
}
