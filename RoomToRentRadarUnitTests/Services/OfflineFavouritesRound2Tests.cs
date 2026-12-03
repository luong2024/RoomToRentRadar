using System.Net;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Services.Favourites.Core;
using RoomToRentRadar.Services.Navigation.Core;

namespace RoomToRentRadarUnitTests.Services;

[TestFixture]
public class OfflineFavouritesRound2Tests
{
    private string _tempDir = null!;
    private string _dbPath = null!;
    private FakeTimeProvider _clock = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-fav-r2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 19, 0, 0, TimeSpan.Zero));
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

    [Test] // T38 (R2-1)
    public async Task T38_R2_QueuedAddAAndK_HoldA_OnlineRemoveK_ReleasesA_NeverSendsStalePutKAndQueueEmpty()
    {
        var server = new FakeServerFavouriteGateway([]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        await coordinator.ToggleFavouriteAsync("a", "Room a", currentKnownState: false);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connectivity.SetOnlineWithoutEvent(true);
        server.HoldPutFor = ("a", entered, release);

        var replay = replayer.ReplayPendingAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await coordinator.RemoveWithUndoAsync("k", "Room k");
        await coordinator.FlushPendingRemovalsAsync();

        release.SetResult();
        await replay.WaitAsync(TimeSpan.FromSeconds(5));
        await replayer.ReplayPendingAsync();

        var remaining = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(server.Contains("k"), Is.False);
            Assert.That(server.PutCount("k"), Is.EqualTo(0));
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(remaining, Is.Empty);
        });
    }

    [Test] // T39 (R2-1)
    public async Task T39_R2_QueuedAddAAndRemoveK_HoldA_OnlineAddK_ReleasesA_NeverSendsStaleDeleteKAfterOnlineAdd()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        await coordinator.ToggleFavouriteAsync("a", "Room a", currentKnownState: false);
        _clock.Advance(TimeSpan.FromSeconds(1));
        coordinator.TrackRoomState("k", isFavourite: true);
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connectivity.SetOnlineWithoutEvent(true);
        server.HoldPutFor = ("a", entered, release);

        var replay = replayer.ReplayPendingAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        var deletesAtAdd = server.DeleteCount("k");

        release.SetResult();
        await replay.WaitAsync(TimeSpan.FromSeconds(5));
        await replayer.ReplayPendingAsync();

        var remaining = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(server.Contains("k"), Is.True);
            Assert.That(server.DeleteCount("k"), Is.EqualTo(deletesAtAdd));
            Assert.That(coordinator.IsFavourite("k"), Is.True);
            Assert.That(remaining, Is.Empty);
        });
    }

    [Test] // T40 (R2-2)
    public async Task T40_R2_QueuedRemoveK_OnlineAddKHeldAfterServerAccepts_ReplayRunsMidFlight_ServerKeepsKHeartRedQueueEmpty()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        coordinator.TrackRoomState("k", isFavourite: true);
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        connectivity.SetOnlineWithoutEvent(true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldAfterPutFor = ("k", entered, release);

        var addTask = coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Must skip the room while online Add is awaiting server response (and must not hang or loop infinitely).
        await replayer.ReplayPendingAsync().WaitAsync(TimeSpan.FromSeconds(3));
        var deletesWhileOnlineInFlight = server.DeleteCount("k");

        release.SetResult();
        var outcome = await addTask;
        await replayer.ReplayPendingAsync();

        var remaining = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.Added));
            Assert.That(deletesWhileOnlineInFlight, Is.EqualTo(0));
            Assert.That(server.DeleteCount("k"), Is.EqualTo(0));
            Assert.That(server.Contains("k"), Is.True);
            Assert.That(coordinator.IsFavourite("k"), Is.True);
            Assert.That(remaining, Is.Empty);
        });
    }

    [Test] // T41 (R2-2 failure rollback)
    public async Task T41_R2_QueuedRemoveK_OnlineAddFailsWith500AfterHold_RevertsHeartKeepsQueuedRemoveAndNextReplaySendsDelete()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        coordinator.TrackRoomState("k", isFavourite: true);
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        connectivity.SetOnlineWithoutEvent(true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldPutFor = ("k", entered, release);
        server.NextPutException = new ApiException("Server Error", HttpStatusCode.InternalServerError);

        var addTask = coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await replayer.ReplayPendingAsync().WaitAsync(TimeSpan.FromSeconds(3));
        var deleteDuringInFlight = server.DeleteCount("k");

        release.SetResult();
        var outcome = await addTask;
        var remainingAfter500 = await queue.GetPendingAsync();

        Assert.Multiple(() =>
        {
            Assert.That(outcome, Is.EqualTo(FavouriteToggleOutcome.Failed));
            Assert.That(deleteDuringInFlight, Is.EqualTo(0));
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(remainingAfter500, Has.Count.EqualTo(1));
            Assert.That(remainingAfter500[0].Kind, Is.EqualTo(PendingOperationKind.RemoveFavourite));
            Assert.That(remainingAfter500[0].RoomId, Is.EqualTo("k"));
        });

        await replayer.ReplayPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(server.DeleteCount("k"), Is.EqualTo(1));
            Assert.That(server.Contains("k"), Is.False);
        });
        Assert.That(await queue.GetPendingAsync(), Is.Empty);
    }

    [Test] // T42 (R2-3 transient 500 on compensating op)
    public async Task T42_R2_CompensatingAddFailsWith500_RequeuesFinalIntentAndSucceedsOnNextReplay()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        coordinator.TrackRoomState("k", isFavourite: true);
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        connectivity.SetOnlineWithoutEvent(true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldDeleteFor = ("k", entered, release);

        var firstReplay = replayer.ReplayPendingAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Online Add runs while old DELETE k is paused in flight; then compensating PUT k fails with 500.
        var addOutcome = await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        Assert.That(addOutcome, Is.EqualTo(FavouriteToggleOutcome.Added));
        server.NextPutException = new ApiException("Server Error", HttpStatusCode.InternalServerError);

        release.SetResult();
        await firstReplay.WaitAsync(TimeSpan.FromSeconds(5));

        var remainingAfter500 = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(remainingAfter500, Has.Count.EqualTo(1));
            Assert.That(remainingAfter500[0].Kind, Is.EqualTo(PendingOperationKind.AddFavourite));
            Assert.That(remainingAfter500[0].RoomId, Is.EqualTo("k"));
        });

        await replayer.ReplayPendingAsync();
        var remainingAfterRetry = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(server.Contains("k"), Is.True);
            Assert.That(coordinator.IsFavourite("k"), Is.True);
            Assert.That(remainingAfterRetry, Is.Empty);
        });
    }

    [Test] // T43 (R2-3 409 Conflict on compensating Add)
    public async Task T43_R2_CompensatingAddReturns409Conflict_RevertsHeartShowsLimitReachedAndClearsQueue()
    {
        var server = new FakeServerFavouriteGateway(["k"]);
        var connectivity = new FakeConnectivity(isOnline: false);
        var delay = new ManualDelayProvider();
        var session = CreateSignedInSession();
        var feedback = Substitute.For<IFavouriteFeedbackService>();
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var gateway = new CachedFavouriteGateway(server, store);
        using var replayer = new PendingOperationReplayer(queue, gateway, connectivity, null, store);
        using var coordinator = new FavouriteCoordinator(gateway, session, delay, feedback, queue, connectivity, replayer);

        var dropped = new List<PendingOperationDroppedEventArgs>();
        replayer.OperationDropped += (_, args) => dropped.Add(args);

        coordinator.TrackRoomState("k", isFavourite: true);
        await coordinator.RemoveWithUndoAsync("k", "Room k");
        delay.CompleteAll();
        await coordinator.FlushPendingRemovalsAsync();
        await Task.Delay(50);

        connectivity.SetOnlineWithoutEvent(true);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldDeleteFor = ("k", entered, release);

        var firstReplay = replayer.ReplayPendingAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var addOutcome = await coordinator.ToggleFavouriteAsync("k", "Room k", currentKnownState: false);
        Assert.That(addOutcome, Is.EqualTo(FavouriteToggleOutcome.Added));
        server.NextPutException = new ApiException("Limit reached", HttpStatusCode.Conflict, "FAVOURITE_LIMIT_EXCEEDED");

        release.SetResult();
        await firstReplay.WaitAsync(TimeSpan.FromSeconds(5));

        var remaining = await queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(coordinator.IsFavourite("k"), Is.False);
            Assert.That(server.Contains("k"), Is.False);
            Assert.That(remaining, Is.Empty);
            Assert.That(dropped, Has.Count.EqualTo(1));
            Assert.That(dropped[0].StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(dropped[0].ErrorResourceKey, Is.EqualTo("Fav_Error_LimitReached"));
        });
        await feedback.Received(1).ShowErrorAsync("Fav_Error_LimitReached", Arg.Any<CancellationToken>());
    }

    private static IAppSession CreateSignedInSession()
    {
        var session = Substitute.For<IAppSession>();
        session.CurrentRole.Returns("Student");
        return session;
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

        public (string Id, TaskCompletionSource Entered, TaskCompletionSource Release)? HoldPutFor { get; set; }

        public (string Id, TaskCompletionSource Entered, TaskCompletionSource Release)? HoldAfterPutFor { get; set; }

        public (string Id, TaskCompletionSource Entered, TaskCompletionSource Release)? HoldDeleteFor { get; set; }

        public Exception? NextPutException { get; set; }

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

        public Task<RoomToRentRadar.Ports.Contracts.Common.PagedResult<RoomToRentRadar.Ports.Contracts.Responses.Favourites.FavouriteDto>> ListMyFavouritesAsync(
            string? campusId = null,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken ct = default)
        {
            return Task.FromResult(new RoomToRentRadar.Ports.Contracts.Common.PagedResult<RoomToRentRadar.Ports.Contracts.Responses.Favourites.FavouriteDto>([], 0, pageNumber, pageSize));
        }

        public async Task AddFavouriteAsync(string roomId, CancellationToken ct = default)
        {
            if (HoldPutFor is { } h && h.Id == roomId)
            {
                HoldPutFor = null;
                h.Entered.TrySetResult();
                await h.Release.Task;
            }

            if (NextPutException is { } ex)
            {
                NextPutException = null;
                throw ex;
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

            if (HoldAfterPutFor is { } after && after.Id == roomId)
            {
                HoldAfterPutFor = null;
                after.Entered.TrySetResult();
                await after.Release.Task;
            }
        }

        public async Task RemoveFavouriteAsync(string roomId, CancellationToken ct = default)
        {
            if (HoldDeleteFor is { } h && h.Id == roomId)
            {
                HoldDeleteFor = null;
                h.Entered.TrySetResult();
                await h.Release.Task;
            }

            if (ApiDown)
            {
                throw new ApiException("Offline", 0, ApiErrorCodes.NetworkError);
            }

            lock (_gate)
            {
                _deletes[roomId] = _deletes.GetValueOrDefault(roomId) + 1;
                _orderedIds.RemoveAll(x => string.Equals(x, roomId, StringComparison.Ordinal));
            }
        }
    }

    private sealed class FakeConnectivity(bool isOnline) : IConnectivity
    {
        private bool _isOnline = isOnline;
        public bool IsOnline => _isOnline;
        public event EventHandler? ConnectivityChanged
        {
            add { }
            remove { }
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
