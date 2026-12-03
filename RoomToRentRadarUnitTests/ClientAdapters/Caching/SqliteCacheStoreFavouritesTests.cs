using Microsoft.Data.Sqlite;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class SqliteCacheStoreFavouritesTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;
    private FakeTimeProvider _clock = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-fav-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
        _clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
    }

    [TearDown]
    public void TearDown()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            foreach (var file in Directory.GetFiles(_tempDir))
            {
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                catch
                {
                }
            }

            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test] // T17 (Round 1 P1 rule: latest operation replaces previous; no cancel-out)
    public async Task Queue_AddThenRemoveSameRoomReplacesWithRemove_AndOtherOpsPersistAcrossRestart()
    {
        var store1 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue1 = new SqlitePendingOperationQueue(store1);

        var addedA = await queue1.EnqueueAddFavouriteAsync("room-a");
        _clock.Advance(TimeSpan.FromSeconds(1));
        var removedA = await queue1.EnqueueRemoveFavouriteAsync("room-a");
        _clock.Advance(TimeSpan.FromSeconds(1));
        var addedB = await queue1.EnqueueAddFavouriteAsync("room-b");

        Assert.Multiple(() =>
        {
            Assert.That(addedA, Is.True);
            Assert.That(removedA, Is.True);
            Assert.That(addedB, Is.True);
        });

        // Simulate app restart with new store/queue pointing to same file.
        var store2 = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue2 = new SqlitePendingOperationQueue(store2);
        var pending = await queue2.GetPendingAsync();

        Assert.That(pending, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(pending[0].RoomId, Is.EqualTo("room-a"));
            Assert.That(pending[0].Kind, Is.EqualTo(PendingOperationKind.RemoveFavourite));
            Assert.That(pending[0].IdempotencyKey, Is.Not.Empty);
            Assert.That(pending[1].RoomId, Is.EqualTo("room-b"));
            Assert.That(pending[1].Kind, Is.EqualTo(PendingOperationKind.AddFavourite));
            Assert.That(pending[1].IdempotencyKey, Is.Not.Empty);
        });
    }

    [Test] // T18
    public async Task Queue_ReAddingSameRoomUpdatesTimestampAndPreservesLastWriteOrder()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);

        await queue.EnqueueAddFavouriteAsync("room-a");
        _clock.Advance(TimeSpan.FromSeconds(2));
        await queue.EnqueueAddFavouriteAsync("room-b");
        _clock.Advance(TimeSpan.FromSeconds(2));
        await queue.EnqueueAddFavouriteAsync("room-a");

        var pending = await queue.GetPendingAsync();

        Assert.That(pending, Has.Count.EqualTo(2));
        Assert.That(pending.Select(p => p.RoomId), Is.EqualTo(new[] { "room-b", "room-a" }));
        Assert.That(pending[0].CreatedAtUtc, Is.LessThan(pending[1].CreatedAtUtc));
    }

    [Test] // T27
    public async Task OpeningPartADatabaseWithPartBStore_PreservesPartACacheAndCompareTrayWithoutVersionBump()
    {
        await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Pooling = false }.ToString()))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE CachedQueries (
                    QueryKey TEXT PRIMARY KEY,
                    Payload TEXT NOT NULL,
                    ETag TEXT NULL,
                    FetchedAtUtc TEXT NOT NULL
                );
                CREATE TABLE CachedRoomDetails (
                    RoomId TEXT NOT NULL,
                    CampusId TEXT NOT NULL,
                    Payload TEXT NOT NULL,
                    ETag TEXT NULL,
                    FetchedAtUtc TEXT NOT NULL,
                    PRIMARY KEY (RoomId, CampusId)
                );
                CREATE TABLE CachedCampuses (
                    Id INTEGER PRIMARY KEY CHECK (Id = 1),
                    Payload TEXT NOT NULL,
                    FetchedAtUtc TEXT NOT NULL
                );
                CREATE TABLE CompareTray (
                    RoomId TEXT PRIMARY KEY,
                    Title TEXT NOT NULL,
                    AddedAtUtc TEXT NOT NULL
                );
                INSERT INTO CachedCampuses (Id, Payload, FetchedAtUtc)
                VALUES (1, '[{"id":"ICTU","name":"ICTU","shortName":"ICTU","latitude":21.5851,"longitude":105.8066,"isDefault":true}]', $ts);
                INSERT INTO CompareTray (RoomId, Title, AddedAtUtc)
                VALUES ('tray-1', 'Tray Room 1', $ts);
                PRAGMA user_version = 1;
                """;
            cmd.Parameters.AddWithValue("$ts", _clock.GetUtcNow().ToString("O"));
            await cmd.ExecuteNonQueryAsync();
        }

        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        using var queue = new SqlitePendingOperationQueue(store);
        var trayStore = new SqliteCompareTrayStore(_dbPath);

        var campuses = await store.GetCampusesAsync();
        var queued = await queue.EnqueueAddFavouriteAsync("room-new");
        await store.SetFavouritesAsync("ICTU", [CreateFavourite("fav-1")], store.Generation);

        var cachedFavs = await store.GetFavouritesAsync("ICTU");
        var pending = await queue.GetPendingAsync();
        var trayItems = await trayStore.LoadAsync();

        await using (var verify = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Pooling = false }.ToString()))
        {
            await verify.OpenAsync();
            await using var verCmd = verify.CreateCommand();
            verCmd.CommandText = "PRAGMA user_version;";
            var version = Convert.ToInt32(await verCmd.ExecuteScalarAsync());
            Assert.That(version, Is.EqualTo(1));
        }

        Assert.Multiple(() =>
        {
            Assert.That(campuses?.Value.Single().Id, Is.EqualTo("ICTU"));
            Assert.That(trayItems.Select(t => t.RoomId), Is.EqualTo(new[] { "tray-1" }));
            Assert.That(queued, Is.True);
            Assert.That(cachedFavs?.Value.Select(f => f.Room.Id), Is.EqualTo(new[] { "fav-1" }));
            Assert.That(pending.Select(p => p.RoomId), Is.EqualTo(new[] { "room-new" }));
        });
    }

    [Test] // T28 & §3B.1
    public async Task Enqueue_WhenDatabaseUnwritableOrGenerationStale_ReturnsFalse_AndReadsWorkOnReadOnlyDb()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        await store.SetFavouritesAsync("ICTU", [CreateFavourite("fav-1")], store.Generation);

        // Stale generation returns false and writes nothing.
        var initialGen = store.Generation;
        await store.ClearAsync();
        var staleWrite = await store.EnqueuePendingOperationAsync(PendingOperationKind.AddFavourite, "room-stale", initialGen);
        Assert.That(staleWrite, Is.False);
        Assert.That(await store.GetPendingOperationsAsync(), Is.Empty);

        // Make database read-only after repopulating favourites: reads succeed, enqueue returns false.
        await store.SetFavouritesAsync("ICTU", [CreateFavourite("fav-1")], store.Generation);
        SqliteConnection.ClearAllPools();
        File.SetAttributes(_dbPath, FileAttributes.ReadOnly);
        try
        {
            var readEntry = await store.GetFavouritesAsync("ICTU");
            using var queue = new SqlitePendingOperationQueue(store);
            var queued = await queue.EnqueueAddFavouriteAsync("room-ro");

            Assert.Multiple(() =>
            {
                Assert.That(readEntry?.Value.Single().Room.Id, Is.EqualTo("fav-1"));
                Assert.That(queued, Is.False);
            });
        }
        finally
        {
            File.SetAttributes(_dbPath, FileAttributes.Normal);
        }
    }

    [Test]
    public async Task CachedFavourites_Respects24HourExpiryAndClearPreservesCompareTray()
    {
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), _clock);
        var tray = new SqliteCompareTrayStore(_dbPath);
        await tray.SaveAsync([new CompareTrayItem("cmp-1", "Compare Room", _clock.GetUtcNow().UtcDateTime)]);

        await store.SetFavouritesAsync("ICTU", [CreateFavourite("fav-1")], store.Generation);
        using var queue = new SqlitePendingOperationQueue(store);
        await queue.EnqueueAddFavouriteAsync("room-queued");

        _clock.Advance(TimeSpan.FromHours(23));
        Assert.That(await store.GetFavouritesAsync("ICTU"), Is.Not.Null);

        _clock.Advance(TimeSpan.FromHours(2));
        Assert.That(await store.GetFavouritesAsync("ICTU"), Is.Null);

        await store.ClearAsync();
        Assert.Multiple(async () =>
        {
            Assert.That(await store.GetPendingOperationsAsync(), Is.Empty);
            Assert.That((await tray.LoadAsync()).Select(t => t.RoomId), Is.EqualTo(new[] { "cmp-1" }));
        });
    }

    private static FavouriteDto CreateFavourite(string roomId) =>
        new(
            new RoomCardDto(
                roomId,
                $"Room {roomId}",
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

    private sealed class FakeTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _now = startUtc;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }
}
