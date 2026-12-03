using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.DeviceAdapters;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Services.Compare.Core;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class SharedSqliteCacheRecoveryTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-shared-sqlite-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "roomtorentradar-cache.db3");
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

    [Test]
    public async Task R1_CorruptFileOnStartup_CompareTrayRecoversFirst_ThenCacheAndTrayBothWork()
    {
        SqliteConnection.ClearAllPools();
        File.WriteAllText(_dbPath, new string('x', 8192));

        var trayStore = new SqliteCompareTrayStore(_dbPath);
        var compareService = new CompareTrayService(trayStore);
        var cacheStore = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);

        Assert.DoesNotThrowAsync(async () => await compareService.EnsureLoadedAsync());
        Assert.That(compareService.Count, Is.Zero);

        var addResult = await compareService.ToggleAsync("r1", "Room 1");
        Assert.That(addResult.Outcome, Is.EqualTo(CompareAddOutcome.Added));
        Assert.That(compareService.Contains("r1"), Is.True);

        await cacheStore.SetQueryAsync("q1", CreatePage("r1"), eTag: null, expectedGeneration: cacheStore.Generation);
        var cached = await cacheStore.GetQueryAsync("q1");
        Assert.That(cached?.Value.Items.Single().Id, Is.EqualTo("r1"));
    }

    [Test]
    public async Task R2_AfterTrayInitialized_CorruptFileRecoveredByCacheFirst_TrayToggleStillWorksAndPersists()
    {
        var trayStore = new SqliteCompareTrayStore(_dbPath);
        var compareService = new CompareTrayService(trayStore);
        var cacheStore = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);

        await compareService.EnsureLoadedAsync();
        await compareService.ToggleAsync("r0", "Room 0");

        SqliteConnection.ClearAllPools();
        File.WriteAllText(_dbPath, new string('x', 8192));

        // Cache recovers first (deletes and recreates DB without CompareTray table)
        await cacheStore.SetQueryAsync("q1", CreatePage("r1"), eTag: null, expectedGeneration: cacheStore.Generation);
        Assert.That(await cacheStore.GetQueryAsync("q1"), Is.Not.Null);

        // Existing tray store/service must still recreate CompareTray and persist new additions.
        var addResult = await compareService.ToggleAsync("r1", "Room 1");
        Assert.That(addResult.Outcome, Is.EqualTo(CompareAddOutcome.Added));

        var reloaded = new CompareTrayService(new SqliteCompareTrayStore(_dbPath));
        await reloaded.EnsureLoadedAsync();
        Assert.That(reloaded.Contains("r1"), Is.True);
    }

    [Test]
    public async Task R3_AfterCacheInitialized_CorruptFileRecoveredByTrayFirst_CacheSetAndGetStillWork()
    {
        var trayStore = new SqliteCompareTrayStore(_dbPath);
        var cacheStore = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);

        await cacheStore.SetQueryAsync("q0", CreatePage("r0"), eTag: null, expectedGeneration: cacheStore.Generation);

        SqliteConnection.ClearAllPools();
        File.WriteAllText(_dbPath, new string('x', 8192));

        // Compare tray recovers first (recreates file without CachedQueries table)
        var loaded = await trayStore.LoadAsync();
        Assert.That(loaded, Is.Empty);
        await trayStore.SaveAsync([new CompareTrayItem("r1", "Room 1", DateTime.UtcNow)]);

        // Existing cache store must still recreate cache tables and persist values.
        await cacheStore.SetQueryAsync("q1", CreatePage("r1"), eTag: null, expectedGeneration: cacheStore.Generation);
        var cached = await cacheStore.GetQueryAsync("q1");
        Assert.That(cached?.Value.Items.Single().Id, Is.EqualTo("r1"));
    }

    [Test]
    public async Task R4_NonCorruptionSqliteError_DoesNotDeleteDatabaseAndPreservesCompareTrayRow()
    {
        await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _dbPath, Pooling = false }.ToString()))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA user_version = 1;
                CREATE TABLE CachedCampuses (Id INTEGER PRIMARY KEY);
                CREATE TABLE CompareTray (
                    RoomId TEXT PRIMARY KEY,
                    Title TEXT NOT NULL,
                    AddedAtUtc TEXT NOT NULL
                );
                INSERT INTO CompareTray (RoomId, Title, AddedAtUtc)
                VALUES ('keep-1', 'Keep Room', '2026-12-01T00:00:00.0000000Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var logger = new RecordingLogger<SqliteCacheStore>();
        var cacheStore = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System, logger);

        // Triggers SQLite error 1 ("table CachedCampuses has no column named Payload"), not corruption (11/26).
        Assert.DoesNotThrowAsync(async () =>
            await cacheStore.SetCampusesAsync(
                [new CampusDto("ICTU", "ICTU", "ICTU", 21.5851, 105.8066, true)],
                cacheStore.Generation));

        Assert.That(File.Exists(_dbPath), Is.True);
        var trayItems = await new SqliteCompareTrayStore(_dbPath).LoadAsync();
        Assert.That(trayItems.Select(i => i.RoomId), Is.EqualTo(new[] { "keep-1" }));
    }

    [Test]
    public async Task ClearAsync_DoesNotDeleteCompareTrayRows()
    {
        var trayStore = new SqliteCompareTrayStore(_dbPath);
        var cacheStore = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System);

        await trayStore.SaveAsync([new CompareTrayItem("r1", "Room 1", DateTime.UtcNow)]);
        await cacheStore.SetQueryAsync("q1", CreatePage("r1"), eTag: null, expectedGeneration: cacheStore.Generation);

        await cacheStore.ClearAsync();

        Assert.That(await cacheStore.GetQueryAsync("q1"), Is.Null);
        var tray = await trayStore.LoadAsync();
        Assert.That(tray.Select(i => i.RoomId), Is.EqualTo(new[] { "r1" }));
    }

    private static PagedResult<RoomCardDto> CreatePage(string roomId) => new(
        [
            new RoomCardDto(
                roomId,
                "Room " + roomId,
                1_500_000,
                18,
                RoomType.BoardingRoom,
                0.5,
                true,
                ListingStatus.Available,
                null,
                21.5851,
                105.8066,
                new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
                false)
        ],
        1,
        1,
        20);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }
}
