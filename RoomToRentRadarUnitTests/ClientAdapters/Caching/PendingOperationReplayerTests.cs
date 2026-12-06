using System.Net;
using Microsoft.Data.Sqlite;
using NSubstitute.ExceptionExtensions;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class PendingOperationReplayerTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;
    private FakeTimeProvider _clock = null!;
    private SqliteCacheStore _store = null!;
    private SqlitePendingOperationQueue _queue = null!;
    private IFavouriteGateway _gateway = null!;
    private StubConnectivity _connectivity = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-replayer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero));
        _store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        _queue = new SqlitePendingOperationQueue(_store);
        _gateway = Substitute.For<IFavouriteGateway>();
        _connectivity = new StubConnectivity(true);
    }

    [TearDown]
    public void TearDown()
    {
        _queue.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test] // T19
    public async Task ReplayPendingAsync_HandlesSuccessNetworkConflictNotFoundForbiddenAndServerError()
    {
        await _queue.EnqueueAddFavouriteAsync("r-204");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueRemoveFavouriteAsync("r-net-1");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueAddFavouriteAsync("r-net-2");

        _gateway.RemoveFavouriteAsync("r-net-1", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Offline", 0, ApiErrorCodes.NetworkError));

        using var replayer = new PendingOperationReplayer(_queue, _gateway, _connectivity);
        await replayer.ReplayPendingAsync();

        // 204 succeeded and was removed; network error stopped loop and kept r-net-1 and r-net-2 in FIFO order.
        var afterNet = await _queue.GetPendingAsync();
        Assert.That(afterNet.Select(x => x.RoomId), Is.EqualTo(new[] { "r-net-1", "r-net-2" }));
        await _gateway.DidNotReceive().AddFavouriteAsync("r-net-2", Arg.Any<CancellationToken>());

        // Fresh queue with 409, 404, 403, 500
        await _store.ClearAsync();
        await _queue.EnqueueAddFavouriteAsync("r-409");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueAddFavouriteAsync("r-404");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueRemoveFavouriteAsync("r-403");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueAddFavouriteAsync("r-500");

        _gateway.AddFavouriteAsync("r-409", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Limit", HttpStatusCode.Conflict, "FAVOURITE_LIMIT_EXCEEDED"));
        _gateway.AddFavouriteAsync("r-404", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Missing", HttpStatusCode.NotFound, "ROOM_NOT_FOUND"));
        _gateway.RemoveFavouriteAsync("r-403", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Forbidden", HttpStatusCode.Forbidden));
        _gateway.AddFavouriteAsync("r-500", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException("Server", HttpStatusCode.InternalServerError));

        var dropped = new List<PendingOperationDroppedEventArgs>();
        replayer.OperationDropped += (_, args) => dropped.Add(args);

        await replayer.ReplayPendingAsync();

        var remaining = await _queue.GetPendingAsync();
        Assert.Multiple(() =>
        {
            Assert.That(remaining, Has.Count.EqualTo(1));
            Assert.That(remaining[0].RoomId, Is.EqualTo("r-500"));
            Assert.That(remaining[0].Attempts, Is.EqualTo(1));

            Assert.That(dropped, Has.Count.EqualTo(3));
            Assert.That(dropped[0].Operation.RoomId, Is.EqualTo("r-409"));
            Assert.That(dropped[0].StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(dropped[0].ErrorResourceKey, Is.EqualTo("Fav_Error_LimitReached"));

            Assert.That(dropped[1].Operation.RoomId, Is.EqualTo("r-404"));
            Assert.That(dropped[1].StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            Assert.That(dropped[2].Operation.RoomId, Is.EqualTo("r-403"));
            Assert.That(dropped[2].StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    [Test] // T20
    public async Task ReplayPendingAsync_WhenTriggeredConcurrently_SendsEachOperationOnce()
    {
        await _queue.EnqueueAddFavouriteAsync("r-1");
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        _gateway.AddFavouriteAsync("r-1", Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            Interlocked.Increment(ref callCount);
            entered.TrySetResult();
            await inFlight.Task;
        });

        using var replayer = new PendingOperationReplayer(_queue, _gateway, _connectivity);
        var first = replayer.ReplayPendingAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Second concurrent trigger (e.g. connectivity event) waits on single-execution lock.
        var second = replayer.ReplayPendingAsync();
        inFlight.SetResult();
        await Task.WhenAll(first, second);

        Assert.That(callCount, Is.EqualTo(1));
        Assert.That(await _queue.GetPendingAsync(), Is.Empty);
    }

    [Test] // T24
    public async Task ReplayPendingAsync_WhenSessionCleared_StopsReplayAndSendsNothing()
    {
        await _queue.EnqueueAddFavouriteAsync("r-1");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueAddFavouriteAsync("r-2");

        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.AddFavouriteAsync("r-1", Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            firstStarted.TrySetResult();
            await releaseFirst.Task;
        });

        using var replayer = new PendingOperationReplayer(_queue, _gateway, _connectivity);
        var task = replayer.ReplayPendingAsync();
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        // Sign-out / account change clears cache & bumps generation while r-1 is in flight.
        await _store.ClearAsync();
        releaseFirst.SetResult();
        await task;

        await _gateway.DidNotReceive().AddFavouriteAsync("r-2", Arg.Any<CancellationToken>());
        Assert.That(await _queue.GetPendingAsync(), Is.Empty);
    }

    [Test] // T26 & G12
    public async Task ConnectivityChangedToOnline_ReplaysTwoOperationsInOrder_AndDisposeUnsubscribes()
    {
        _connectivity.SetOnline(false);
        await _queue.EnqueueAddFavouriteAsync("r-first");
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _queue.EnqueueRemoveFavouriteAsync("r-second");

        var calls = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _gateway.AddFavouriteAsync("r-first", Arg.Any<CancellationToken>()).Returns(ci =>
        {
            calls.Add("ADD:r-first");
            return Task.CompletedTask;
        });
        _gateway.RemoveFavouriteAsync("r-second", Arg.Any<CancellationToken>()).Returns(ci =>
        {
            calls.Add("DEL:r-second");
            done.TrySetResult();
            return Task.CompletedTask;
        });

        var replayer = new PendingOperationReplayer(_queue, _gateway, _connectivity);
        _connectivity.SetOnline(true);

        await done.Task.WaitAsync(TimeSpan.FromSeconds(2));
        // Allow RemoveAsync inside replayer loop to finish cleanly
        await replayer.ReplayPendingAsync();

        Assert.That(calls, Is.EqualTo(new[] { "ADD:r-first", "DEL:r-second" }));
        Assert.That(await _queue.GetPendingAsync(), Is.Empty);

        replayer.Dispose();
        Assert.That(_connectivity.SubscriberCount, Is.Zero);
    }

    private sealed class StubConnectivity(bool isOnline) : IConnectivity
    {
        private bool _isOnline = isOnline;
        private EventHandler? _changed;

        public bool IsOnline => _isOnline;
        public int SubscriberCount { get; private set; }

        public event EventHandler? ConnectivityChanged
        {
            add
            {
                _changed += value;
                SubscriberCount++;
            }
            remove
            {
                _changed -= value;
                SubscriberCount--;
            }
        }

        public void SetOnline(bool value)
        {
            _isOnline = value;
            _changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
