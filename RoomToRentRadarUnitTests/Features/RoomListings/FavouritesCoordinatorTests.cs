using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Core.Models.Authentication;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavouritesCoordinatorTests
{
    [Test]
    public async Task SetFavouriteAsync_AddAndRemove_UsesSameSessionAndService()
    {
        var (session, user) = CreateSession();
        var service = new Mock<IFavouritesService>();
        var coordinator = new FavouritesCoordinator(service.Object, session.Object);
        var stamp = coordinator.CaptureSession();

        Assert.That(await coordinator.SetFavouriteAsync("room-1", true, stamp), Is.True);
        Assert.That(await coordinator.SetFavouriteAsync("room-1", false, stamp), Is.True);

        Assert.That(stamp.UserId, Is.EqualTo(user.Id));
        service.Verify(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);
        service.Verify(item => item.RemoveFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SetFavouriteAsync_WhileSameRoomIsBusy_RejectsDuplicateRequest()
    {
        var (session, _) = CreateSession();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IFavouritesService>();
        service.Setup(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>())).Returns(pending.Task);
        var coordinator = new FavouritesCoordinator(service.Object, session.Object);
        var stamp = coordinator.CaptureSession();

        var first = coordinator.SetFavouriteAsync("room-1", true, stamp);
        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.True);
        Assert.That(await coordinator.SetFavouriteAsync("room-1", true, stamp), Is.False);
        pending.SetResult();
        Assert.That(await first, Is.True);
        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.False);
        service.Verify(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task SetFavouriteAsync_WhenSessionChanges_DoesNotApplyOldResultOrBlockNewAccount()
    {
        var (session, user) = CreateSession();
        var currentUser = user;
        var epoch = 1L;
        session.SetupGet(item => item.CurrentUser).Returns(() => currentUser);
        session.SetupGet(item => item.SessionEpoch).Returns(() => epoch);
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IFavouritesService>();
        service.SetupSequence(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()))
            .Returns(pending.Task).Returns(Task.CompletedTask);
        var coordinator = new FavouritesCoordinator(service.Object, session.Object);
        var oldStamp = coordinator.CaptureSession();

        var oldRequest = coordinator.SetFavouriteAsync("room-1", true, oldStamp);
        currentUser = user with { Id = Guid.NewGuid() };
        epoch = 2;
        Assert.That(await coordinator.SetFavouriteAsync("room-1", true, oldStamp), Is.False);
        Assert.That(await coordinator.SetFavouriteAsync("room-1", true, coordinator.CaptureSession()), Is.True);
        pending.SetResult();
        Assert.That(await oldRequest, Is.False);
        service.Verify(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SetFavouriteAsync_WhenMutationFails_ReleasesBusyState(bool add)
    {
        var (session, _) = CreateSession();
        var service = new Mock<IFavouritesService>();
        if (add)
        {
            service.Setup(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("offline"));
        }
        else
        {
            service.Setup(item => item.RemoveFavouriteAsync("room-1", It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("offline"));
        }
        var coordinator = new FavouritesCoordinator(service.Object, session.Object);

        Assert.That(async () => await coordinator.SetFavouriteAsync("room-1", add, coordinator.CaptureSession()),
            Throws.TypeOf<HttpRequestException>());
        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.False);
    }

    [Test]
    public async Task SetFavouriteAsync_WhenSameSessionTokenRefreshesDuringActiveMutation_PreservesLockUntilCompletion()
    {
        var (session, user) = CreateSession();
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new Mock<IFavouritesService>();
        service.Setup(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()))
            .Returns(pending.Task);
        var coordinator = new FavouritesCoordinator(service.Object, session.Object);
        var stamp = coordinator.CaptureSession();

        var firstRequest = coordinator.SetFavouriteAsync("room-1", true, stamp);
        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.True);

        var refreshedUser = user with { Email = "refreshed@example.com" };
        session.SetupGet(item => item.CurrentUser).Returns(refreshedUser);
        session.Raise(item => item.CurrentUserChanged += null!, session.Object, refreshedUser);

        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.True);
        Assert.That(await coordinator.SetFavouriteAsync("room-1", true, coordinator.CaptureSession()), Is.False);
        service.Verify(item => item.AddFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);

        pending.SetResult();
        Assert.That(await firstRequest, Is.True);
        Assert.That(coordinator.IsMutationInFlight("room-1"), Is.False);
        Assert.That(await coordinator.SetFavouriteAsync("room-1", false, coordinator.CaptureSession()), Is.True);
        service.Verify(item => item.RemoveFavouriteAsync("room-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    private static (Mock<IAuthenticationSessionService> Session, AuthUser User) CreateSession()
    {
        var user = new AuthUser(Guid.NewGuid(), "student@example.com", "Student", "LOCAL", true);
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(item => item.IsAuthenticated).Returns(true);
        session.SetupGet(item => item.CurrentUser).Returns(user);
        session.SetupGet(item => item.SessionEpoch).Returns(1);
        return (session, user);
    }
}
