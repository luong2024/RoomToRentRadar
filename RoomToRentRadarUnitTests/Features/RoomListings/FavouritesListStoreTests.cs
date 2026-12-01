using Moq;
using RoomToRentRadar.Core.Interfaces;
using RoomToRentRadar.Models.RoomListings;
using RoomToRentRadar.Services.RoomListings;

namespace RoomToRentRadarUnitTests.Features.RoomListings;

[TestFixture]
public sealed class FavouritesListStoreTests
{
    [Test]
    public async Task LoadAsync_ConcurrentCallsShareOneRequest()
    {
        var response = new TaskCompletionSource<IReadOnlyList<RoomListItemModel>>();
        var (store, service, _) = CreateStore();
        service.Setup(item => item.GetMyFavouritesAsync(It.IsAny<CancellationToken>()))
            .Returns(response.Task);

        var first = store.LoadAsync();
        var second = store.LoadAsync();
        Assert.That(second, Is.SameAs(first));

        response.SetResult([Room("room-1")]);
        var result = await first;
        Assert.Multiple(() =>
        {
            Assert.That(result.Loaded, Is.True);
            Assert.That(store.Cache.Count, Is.EqualTo(1));
            Assert.That(store.IsLoading, Is.False);
        });
        service.Verify(item => item.GetMyFavouritesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task LoadAsync_MutationDuringReadRetriesBeforeReplacingCache()
    {
        var staleResponse = new TaskCompletionSource<IReadOnlyList<RoomListItemModel>>();
        var (store, service, _) = CreateStore();
        service.SetupSequence(item => item.GetMyFavouritesAsync(It.IsAny<CancellationToken>()))
            .Returns(staleResponse.Task)
            .ReturnsAsync([Room("room-1")]);

        var load = store.LoadAsync();
        store.Cache.Apply(Room("room-1"), true);
        staleResponse.SetResult([]);
        var result = await load;

        Assert.Multiple(() =>
        {
            Assert.That(result.Loaded, Is.True);
            Assert.That(store.Cache.Rooms.Select(item => item.Id), Is.EqualTo(new[] { "room-1" }));
        });
        service.Verify(item => item.GetMyFavouritesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Test]
    public async Task Reset_WhileReadIsInFlight_DiscardsOldSessionResponse()
    {
        var oldResponse = new TaskCompletionSource<IReadOnlyList<RoomListItemModel>>();
        var (store, service, setEpoch) = CreateStore();
        service.SetupSequence(item => item.GetMyFavouritesAsync(It.IsAny<CancellationToken>()))
            .Returns(oldResponse.Task)
            .ReturnsAsync([Room("new-room")]);

        var oldLoad = store.LoadAsync();
        setEpoch(2);
        store.Reset();
        var newLoad = await store.LoadAsync();
        oldResponse.SetResult([Room("old-room")]);
        var oldResult = await oldLoad;

        Assert.Multiple(() =>
        {
            Assert.That(newLoad.Loaded, Is.True);
            Assert.That(oldResult.Loaded, Is.False);
            Assert.That(store.Cache.Rooms.Select(item => item.Id), Is.EqualTo(new[] { "new-room" }));
            Assert.That(store.IsLoading, Is.False);
        });
    }

    private static RoomListItemModel Room(string id) => new() { Id = id, Title = id, Address = "Test address" };

    private static (FavouritesListStore Store, Mock<IFavouritesService> Service, Action<long> SetEpoch) CreateStore()
    {
        long epoch = 1;
        var service = new Mock<IFavouritesService>();
        var session = new Mock<IAuthenticationSessionService>();
        session.SetupGet(item => item.IsAuthenticated).Returns(true);
        var coordinator = new Mock<IFavouritesCoordinator>();
        coordinator.Setup(item => item.CaptureSession()).Returns(() => new FavouriteSessionStamp(epoch, Guid.Empty));
        coordinator.Setup(item => item.IsCurrentSession(It.IsAny<FavouriteSessionStamp>()))
            .Returns((FavouriteSessionStamp stamp) => stamp.Epoch == epoch);
        return (new FavouritesListStore(service.Object, session.Object, coordinator.Object, new FavouritesCache()),
            service, value => epoch = value);
    }
}
