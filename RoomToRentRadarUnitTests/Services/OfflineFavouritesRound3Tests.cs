using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Services;

/// <summary>
/// Review round 3 of T00.21: resuming after sign-in must overlay the offline queue on the cached hearts
/// (US06 AC1, UC-10 A3, ADR-004) and tell listeners about every resulting change.
/// </summary>
[TestFixture]
public class OfflineFavouritesRound3Tests
{
    private IFavouriteGateway _gateway = null!;
    private IAppSession _appSession = null!;
    private IPendingOperationQueue _queue = null!;
    private ICachedFavouritesReader _cacheReader = null!;

    [SetUp]
    public void SetUp()
    {
        _gateway = Substitute.For<IFavouriteGateway>();
        _appSession = Substitute.For<IAppSession>();
        _appSession.CurrentRole.Returns("Student");
        _queue = Substitute.For<IPendingOperationQueue>();
        _queue.GetPendingStatesSnapshot().Returns(new Dictionary<string, PendingOperationKind>());
        _cacheReader = Substitute.For<ICachedFavouritesReader>();
    }

    [Test] // Review R3-M2(a)
    public async Task ResumeSignedInWork_WhenCachedRoomHasQueuedRemove_NeverAnnouncesItAsFavourite()
    {
        ArrangeQueue(Op(PendingOperationKind.RemoveFavourite, "room-removed"));
        ArrangeCache("room-removed", "room-kept");
        using var sut = CreateSut();
        var events = new List<(string RoomId, bool IsFavourite)>();
        sut.FavouriteChanged += (_, e) => events.Add((e.RoomId, e.IsFavourite));

        _appSession.RoleChanged += Raise.Event();
        await WaitForAsync(() => sut.IsFavourite("room-kept"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsFavourite("room-removed"), Is.False);
            Assert.That(events, Does.Contain(("room-kept", true)));
            Assert.That(events.Select(e => e.RoomId), Does.Not.Contain("room-removed"));
        });
    }

    [Test] // Review R3-M2(b)
    public async Task ResumeSignedInWork_WhenAddQueuedOffline_AnnouncesFavouriteSoHeartTurnsOn()
    {
        ArrangeQueue(Op(PendingOperationKind.AddFavourite, "room-added"));
        ArrangeCache("room-kept");
        using var sut = CreateSut();
        var events = new List<(string RoomId, bool IsFavourite)>();
        sut.FavouriteChanged += (_, e) => events.Add((e.RoomId, e.IsFavourite));

        _appSession.RoleChanged += Raise.Event();
        await WaitForAsync(() => sut.IsFavourite("room-added"));

        Assert.Multiple(() =>
        {
            Assert.That(sut.IsFavourite("room-kept"), Is.True);
            Assert.That(events, Does.Contain(("room-added", true)));
        });
    }

    [Test] // Review R3-M2: last queued change per room wins
    public async Task ResumeSignedInWork_WhenRoomHasAddThenRemoveQueued_TreatsItAsNotFavourite()
    {
        ArrangeQueue(
            Op(PendingOperationKind.AddFavourite, "room-flip"),
            Op(PendingOperationKind.RemoveFavourite, "room-flip"));
        ArrangeCache("room-kept");
        using var sut = CreateSut();

        _appSession.RoleChanged += Raise.Event();
        await WaitForAsync(() => sut.IsFavourite("room-kept"));

        Assert.That(sut.IsFavourite("room-flip"), Is.False);
    }

    private FavouriteCoordinator CreateSut() =>
        new(_gateway, _appSession, pendingQueue: _queue, cachedFavouritesReader: _cacheReader);

    private void ArrangeQueue(params PendingOperation[] operations) =>
        _queue.GetPendingAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<PendingOperation>>(operations));

    private void ArrangeCache(params string[] roomIds) =>
        _cacheReader.PeekFavouritesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new CacheEntry<IReadOnlyList<FavouriteDto>>(
                roomIds.Select(MakeFavourite).ToList(),
                null,
                DateTimeOffset.UtcNow));

    private static PendingOperation Op(PendingOperationKind kind, string roomId) =>
        new(Guid.NewGuid().ToString("N"), kind, roomId, Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow, 0);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        // Let the rest of the resume work (events after the wait condition) finish.
        await Task.Delay(50);
    }

    private static FavouriteDto MakeFavourite(string id) =>
        new(
            new RoomCardDto(
                id,
                $"Room {id}",
                1_500_000,
                20,
                RoomType.BoardingRoom,
                0.5,
                true,
                ListingStatus.Available,
                null,
                21.5851,
                105.8066,
                new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                true),
            new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
}
