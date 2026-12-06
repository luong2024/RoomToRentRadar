using System.Net;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.PageModels;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;
using ViewState = RoomToRentRadar.PageModels.Base.ViewState;

namespace RoomToRentRadarUnitTests.Services;

[TestFixture]
public class OfflineFavouritesRound1Tests
{
    private string _tempDir = null!;
    private string _dbPath = null!;
    private FakeTimeProvider _clock = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-fav-r1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 18, 0, 0, TimeSpan.Zero));
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test] // T29 (P1)
    public async Task T29_P1_ServerHasZ_OfflineRemoveAddRemove_SyncsSingleDeleteZeroPutAndRemovesFromServer()
    {
        var server = new FakeServerFavouriteGateway(["z"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);
        coordinator.TrackRoomState("z", isFavourite: true);

        await coordinator.ToggleFavouriteAsync("z", "Room z", currentKnownState: true);
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        await coordinator.ToggleFavouriteAsync("z", "Room z", currentKnownState: false);
        _clock.Advance(TimeSpan.FromSeconds(1));

        await coordinator.ToggleFavouriteAsync("z", "Room z", currentKnownState: true);
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        connectivity.SetOnline(true);
        await replayer.ReplayPendingAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(server.Contains("z"), Is.False);
            Assert.That(server.DeleteCount("z"), Is.EqualTo(1));
            Assert.That(server.PutCount("z"), Is.Zero);
            Assert.That(await queue.GetPendingAsync(), Is.Empty);
        });
    }

    [Test] // T30 (P2)
    public async Task T30_P2_ApiDownOnlineAddK_ThenApiUpRemoveK_ClearsQueueTurnsHeartOffAndDoesNotReAdd()
    {
        var server = new FakeServerFavouriteGateway([]) { ApiDown = true };
        var connectivity = new FakeConnectivity(isOnline: true);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        var addOutcome = await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        Assert.That(addOutcome, Is.EqualTo(FavouriteToggleOutcome.QueuedOffline));
        Assert.That(coordinator.IsFavourite("k"), Is.True);

        server.ApiDown = false;
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        await coordinator.FlushPendingRemovalsAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(await queue.GetPendingAsync(), Is.Empty);
        });

        await replayer.ReplayPendingAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(server.Contains("k"), Is.False);
            Assert.That(await queue.GetPendingAsync(), Is.Empty);
        });
    }

    [Test] // T31 (P2 opposite)
    public async Task T31_P2_PendingRemoveK_ThenAddKOnline_ClearsQueueKeepsHeartOnAndServerHasK()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);
        coordinator.TrackRoomState("k", isFavourite: true);

        await coordinator.RemoveWithUndoAsync("k", "Room k");
        await coordinator.FlushPendingRemovalsAsync();
        Assert.That(coordinator.IsFavourite("k"), Is.False);
        Assert.That((await queue.GetPendingAsync()).Select(p => p.Kind), Is.EqualTo(new[] { PendingOperationKind.RemoveFavourite }));

        connectivity.SetOnlineWithoutEvent(true);
        var addOutcome = await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        await replayer.ReplayPendingAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(addOutcome, Is.EqualTo(FavouriteToggleOutcome.Added));
            Assert.That(coordinator.IsFavourite("k"), Is.True);
            Assert.That(server.Contains("k"), Is.True);
            Assert.That(await queue.GetPendingAsync(), Is.Empty);
        });
    }

    [Test] // T32 (P2 race while replayer is mid-flight)
    public async Task T32_P2_ReplayerStalledOnOldOp_UserClicksOppositeOnline_ServerMatchesFinalClickAndQueueEmpty()
    {
        var server = new FakeServerFavouriteGateway([]);
        var addGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var addEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldFirstPutGate = (addEntered, addGate);

        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);

        connectivity.SetOnlineWithoutEvent(true);
        var replayTask = replayer.ReplayPendingAsync();
        await addEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // User is now online and clicks Remove while old AddFavourite("k") is stalled in flight.
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        await coordinator.FlushPendingRemovalsAsync();

        // Release old stalled AddFavourite("k") call on server.
        addGate.SetResult();
        await replayTask.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Multiple(async () =>
        {
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(server.Contains("k"), Is.False);
            Assert.That(await queue.GetPendingAsync(), Is.Empty);
        });
    }

    [Test] // T33 (P3)
    public async Task T33_P3_LoadedTwoPagesOf30Rooms_ApiDownRefreshThenReturnToTab_KeepsAll30Offline()
    {
        var ids = Enumerable.Range(1, 30).Select(i => $"r{i:D2}").ToArray();
        var server = new FakeServerFavouriteGateway(ids);
        var connectivity = new FakeConnectivity(isOnline: true);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = CreateCampusSelection();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        var sut = new SavedPageModel(
            session, navigation, gateway, coordinator, campusSelection,
            cachedFavouritesReader: gateway, pendingOperationQueue: queue, replayer: replayer);

        await sut.InitializeAsync();
        await sut.LoadMoreCommand.ExecuteAsync(null);
        Assert.That(sut.Favourites, Has.Count.EqualTo(30));

        server.ApiDown = true;
        await sut.RefreshListCommand.ExecuteAsync(null);
        Assert.That(sut.State, Is.EqualTo(ViewState.Offline));

        await sut.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(sut.State, Is.EqualTo(ViewState.Offline));
            Assert.That(sut.HasContent, Is.True);
            Assert.That(sut.Favourites, Has.Count.EqualTo(30));
        });
    }

    [Test] // T34 (P4)
    public async Task T34_P4_CacheHasA_OnlineAddCAndRemoveA_ApiDown_ReopenSavedPreservesCAndExcludesA()
    {
        var server = new FakeServerFavouriteGateway(["a"]);
        var connectivity = new FakeConnectivity(isOnline: true);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = CreateCampusSelection();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        var firstSaved = new SavedPageModel(
            session, navigation, gateway, coordinator, campusSelection,
            cachedFavouritesReader: gateway, pendingOperationQueue: queue, replayer: replayer);
        await firstSaved.InitializeAsync();

        // Online: add c, remove a; also re-inject stale cache [a] to prove cache never overwrites live session heart states.
        await coordinator.ToggleFavouriteAsync("c", "Room c", currentKnownState: false);
        await coordinator.RemoveWithUndoAsync("a", "Room a");
        await coordinator.FlushPendingRemovalsAsync();
        await store.SetFavouritesAsync("ICTU", [FakeServerFavouriteGateway.MakeFavourite("a")], store.Generation);

        server.ApiDown = true;
        var secondSaved = new SavedPageModel(
            session, navigation, gateway, coordinator, campusSelection,
            cachedFavouritesReader: gateway, pendingOperationQueue: queue, replayer: replayer);
        await secondSaved.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(coordinator.IsFavourite("c"), Is.True);
            Assert.That(coordinator.IsFavourite("a"), Is.False);
            Assert.That(secondSaved.Favourites.Select(f => f.Card.Id), Does.Not.Contain("a"));
        });
    }

    [Test] // T35 (P5 online remove)
    public async Task T35_P5_CacheHasAB_OnlineRemoveA_RestartOfflineShowsOnlyB()
    {
        var server = new FakeServerFavouriteGateway(["a", "b"]);
        var connectivity1 = new FakeConnectivity(isOnline: true);
        var delay1 = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = CreateCampusSelection();
        var feedback = Substitute.For<IFavouriteFeedbackService>();

        var store1 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using (var queue1 = new SqlitePendingOperationQueue(store1))
        {
            var gw1 = new CachedFavouriteGateway(server, store1);
            using var rep1 = new PendingOperationReplayer(queue1, gw1, connectivity1);
            using var coord1 = new FavouriteCoordinator(gw1, session, delay1, feedback, queue1, connectivity1, rep1);

            var saved1 = new SavedPageModel(
                session, navigation, gw1, coord1, campusSelection,
                cachedFavouritesReader: gw1, pendingOperationQueue: queue1, replayer: rep1);
            await saved1.InitializeAsync();

            await coord1.RemoveWithUndoAsync("a", "Room a");
            await coord1.FlushPendingRemovalsAsync();
        }

        // Fresh instances offline (simulating app restart)
        server.ApiDown = true;
        var connectivity2 = new FakeConnectivity(isOnline: false);
        var store2 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue2 = new SqlitePendingOperationQueue(store2);
        var gw2 = new CachedFavouriteGateway(server, store2);
        using var rep2 = new PendingOperationReplayer(queue2, gw2, connectivity2);
        using var coord2 = new FavouriteCoordinator(gw2, session, new ManualDelayProvider(), feedback, queue2, connectivity2, rep2);

        var saved2 = new SavedPageModel(
            session, navigation, gw2, coord2, campusSelection,
            cachedFavouritesReader: gw2, pendingOperationQueue: queue2, replayer: rep2);
        await saved2.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(saved2.State, Is.EqualTo(ViewState.Offline));
            Assert.That(saved2.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "b" }));
            Assert.That(coord2.IsFavourite("a"), Is.False);
            Assert.That(coord2.IsFavourite("b"), Is.True);
        });
    }

    [Test] // T36 (P5 offline remove synced via replayer)
    public async Task T36_P5_CacheHasAB_OfflineRemoveASyncedByReplayer_RestartOfflineShowsOnlyB()
    {
        var server = new FakeServerFavouriteGateway(["a", "b"]);
        var connectivity1 = new FakeConnectivity(isOnline: true);
        var session = CreateSignedInSession();
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = CreateCampusSelection();
        var feedback = Substitute.For<IFavouriteFeedbackService>();

        var store1 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using (var queue1 = new SqlitePendingOperationQueue(store1))
        {
            var gw1 = new CachedFavouriteGateway(server, store1);
            using var rep1 = new PendingOperationReplayer(queue1, gw1, connectivity1);
            using var coord1 = new FavouriteCoordinator(gw1, session, new ManualDelayProvider(), feedback, queue1, connectivity1, rep1);

            var saved1 = new SavedPageModel(
                session, navigation, gw1, coord1, campusSelection,
                cachedFavouritesReader: gw1, pendingOperationQueue: queue1, replayer: rep1);
            await saved1.InitializeAsync();

            connectivity1.SetOnlineWithoutEvent(false);
            await coord1.RemoveWithUndoAsync("a", "Room a");
            await coord1.FlushPendingRemovalsAsync();

            connectivity1.SetOnline(true);
            await rep1.ReplayPendingAsync();
        }

        // Fresh instances offline (simulating app restart)
        server.ApiDown = true;
        var connectivity2 = new FakeConnectivity(isOnline: false);
        var store2 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue2 = new SqlitePendingOperationQueue(store2);
        var gw2 = new CachedFavouriteGateway(server, store2);
        using var rep2 = new PendingOperationReplayer(queue2, gw2, connectivity2);
        using var coord2 = new FavouriteCoordinator(gw2, session, new ManualDelayProvider(), feedback, queue2, connectivity2, rep2);

        var saved2 = new SavedPageModel(
            session, navigation, gw2, coord2, campusSelection,
            cachedFavouritesReader: gw2, pendingOperationQueue: queue2, replayer: rep2);
        await saved2.InitializeAsync();

        Assert.Multiple(() =>
        {
            Assert.That(saved2.State, Is.EqualTo(ViewState.Offline));
            Assert.That(saved2.Favourites.Select(f => f.Card.Id), Is.EqualTo(new[] { "b" }));
        });
    }

    [Test] // T37 (O1 empty cache vs uncached)
    public async Task T37_O1_EmptyServerCachedOnline_ReopenOfflineShowsEmptyAndOfflineBannerNotError()
    {
        var server = new FakeServerFavouriteGateway([]);
        var connectivity = new FakeConnectivity(isOnline: true);
        var session = CreateSignedInSession();
        var navigation = Substitute.For<INavigationService>();
        var campusSelection = CreateCampusSelection();
        var feedback = Substitute.For<IFavouriteFeedbackService>();

        var store1 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using (var queue1 = new SqlitePendingOperationQueue(store1))
        {
            var gw1 = new CachedFavouriteGateway(server, store1);
            using var rep1 = new PendingOperationReplayer(queue1, gw1, connectivity);
            using var coord1 = new FavouriteCoordinator(gw1, session, new ManualDelayProvider(), feedback, queue1, connectivity, rep1);

            var saved1 = new SavedPageModel(
                session, navigation, gw1, coord1, campusSelection,
                cachedFavouritesReader: gw1, pendingOperationQueue: queue1, replayer: rep1);
            await saved1.InitializeAsync();
            Assert.That(saved1.State, Is.EqualTo(ViewState.Empty));
        }

        // Fresh instances offline
        server.ApiDown = true;
        var connectivity2 = new FakeConnectivity(isOnline: false);
        var store2 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue2 = new SqlitePendingOperationQueue(store2);
        var gw2 = new CachedFavouriteGateway(server, store2);
        using var rep2 = new PendingOperationReplayer(queue2, gw2, connectivity2);
        using var coord2 = new FavouriteCoordinator(gw2, session, new ManualDelayProvider(), feedback, queue2, connectivity2, rep2);

        var saved2 = new SavedPageModel(
            session, navigation, gw2, coord2, campusSelection,
            cachedFavouritesReader: gw2, pendingOperationQueue: queue2, replayer: rep2);
        await saved2.InitializeAsync();

        var layout = StateLayout.Resolve(saved2.State, saved2.HasContent);
        Assert.Multiple(() =>
        {
            Assert.That(saved2.State, Is.EqualTo(ViewState.Offline));
            Assert.That(saved2.HasContent, Is.False);
            Assert.That(saved2.Favourites, Is.Empty);
            Assert.That(layout.ShowBanner, Is.True);
            Assert.That(layout.ShowEmpty, Is.True);
            Assert.That(layout.ShowFullError, Is.False);
        });
    }

    private static IAppSession CreateSignedInSession()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Student");
        return session;
    }

    private static ICampusSelectionService CreateCampusSelection()
    {
        var campus = Substitute.For<ICampusSelectionService>();
        campus.SelectedCampusId.Returns("ICTU");
        return campus;
    }

    private sealed class FakeServerFavouriteGateway : IFavouriteGateway
    {
        private readonly Lock _gate = new();
        private readonly List<string> _orderedIds;
        private readonly Dictionary<string, int> _puts = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _deletes = new(StringComparer.Ordinal);

        public FakeServerFavouriteGateway(IEnumerable<string> initialIds)
        {
            _orderedIds = [.. initialIds];
        }

        public bool ApiDown { get; set; }

        public (TaskCompletionSource Entered, TaskCompletionSource Release)? HoldFirstPutGate { get; set; }

        public bool Contains(string id)
        {
            lock (_gate)
            {
                return _orderedIds.Contains(id, StringComparer.Ordinal);
            }
        }

        public int PutCount(string id)
        {
            lock (_gate)
            {
                return _puts.GetValueOrDefault(id);
            }
        }

        public int DeleteCount(string id)
        {
            lock (_gate)
            {
                return _deletes.GetValueOrDefault(id);
            }
        }

        public Task<PagedResult<FavouriteDto>> ListMyFavouritesAsync(
            string? campusId = null,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken ct = default)
        {
            if (ApiDown)
            {
                return Task.FromException<PagedResult<FavouriteDto>>(
                    new ApiException("Offline", 0, ApiErrorCodes.NetworkError));
            }

            lock (_gate)
            {
                var items = _orderedIds
                    .Skip((pageNumber - 1) * pageSize)
                    .Take(pageSize)
                    .Select(MakeFavourite)
                    .ToList();
                return Task.FromResult(new PagedResult<FavouriteDto>(items, _orderedIds.Count, pageNumber, pageSize));
            }
        }

        public async Task AddFavouriteAsync(string roomId, CancellationToken ct = default)
        {
            var gate = HoldFirstPutGate;
            if (gate is not null)
            {
                HoldFirstPutGate = null;
                gate.Value.Entered.TrySetResult();
                await gate.Value.Release.Task;
            }

            if (ApiDown)
            {
                throw new ApiException("Offline", 0, ApiErrorCodes.NetworkError);
            }

            lock (_gate)
            {
                _puts[roomId] = _puts.GetValueOrDefault(roomId) + 1;
                if (!_orderedIds.Contains(roomId, StringComparer.Ordinal))
                {
                    _orderedIds.Add(roomId);
                }
            }
        }

        public Task RemoveFavouriteAsync(string roomId, CancellationToken ct = default)
        {
            if (ApiDown)
            {
                return Task.FromException(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));
            }

            lock (_gate)
            {
                _deletes[roomId] = _deletes.GetValueOrDefault(roomId) + 1;
                _orderedIds.RemoveAll(x => string.Equals(x, roomId, StringComparison.Ordinal));
                return Task.CompletedTask;
            }
        }

        public static FavouriteDto MakeFavourite(string id) =>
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

    private sealed class FakeConnectivity(bool isOnline) : IConnectivity
    {
        private bool _isOnline = isOnline;
        public bool IsOnline => _isOnline;
        public event EventHandler? ConnectivityChanged;

        public void SetOnline(bool value)
        {
            _isOnline = value;
            ConnectivityChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetOnlineWithoutEvent(bool value) => _isOnline = value;
    }

    private sealed class ManualDelayProvider : IDelayProvider
    {
        private readonly List<TaskCompletionSource> _pending = [];

        public Task DelayAsync(TimeSpan delay, CancellationToken ct = default)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled(ct));
            lock (_pending)
            {
                _pending.Add(tcs);
            }

            return tcs.Task;
        }

        public void CompleteAll()
        {
            List<TaskCompletionSource> copy;
            lock (_pending)
            {
                copy = [.. _pending];
                _pending.Clear();
            }

            foreach (var tcs in copy)
            {
                tcs.TrySetResult();
            }
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
