using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Photos;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadarUnitTests.ClientAdapters.Caching;

[TestFixture]
public class SqliteCacheStoreTests
{
    private string _tempDir = null!;
    private string _dbPath = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "rtr-cache-tests-" + Guid.NewGuid().ToString("N"));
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
    public async Task QueryCache_HitMissAnd24HourExpiry_BehavesCorrectlyWithoutExtendingOnRead()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        Assert.That(await store.GetQueryAsync("missing-key"), Is.Null);

        var page = CreatePage("r1");
        await store.SetQueryAsync("q1", page, eTag: null, expectedGeneration: store.Generation);

        var hit = await store.GetQueryAsync("q1");
        Assert.That(hit, Is.Not.Null);
        Assert.That(hit!.Value.Items.Single().Id, Is.EqualTo("r1"));

        clock.Advance(TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59));
        var beforeExpiry = await store.GetQueryAsync("q1");
        Assert.That(beforeExpiry, Is.Not.Null);

        // Reading before expiry must not extend FetchedAtUtc.
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.That(await store.GetQueryAsync("q1"), Is.Null);
    }

    [Test]
    public async Task RoomDetailAndCampusCache_HitMissAnd7DayExpiry_BehaveCorrectly()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        Assert.That(await store.GetRoomDetailAsync("r1", "campus-ictu"), Is.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Null);

        var detail = CreateDetail("r1", distanceKm: 0.5);
        var campuses = new List<CampusDto> { new("campus-ictu", "ICTU", "ICTU", 21.5851, 105.8066, true) };
        await store.SetRoomDetailAsync("r1", "campus-ictu", detail, "W/\"e1\"", store.Generation);
        await store.SetCampusesAsync(campuses, store.Generation);

        clock.Advance(TimeSpan.FromDays(6) + TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59));
        var detailBefore = await store.GetRoomDetailAsync("r1", "campus-ictu");
        var campusesBefore = await store.GetCampusesAsync();
        Assert.That(detailBefore, Is.Not.Null);
        Assert.That(detailBefore!.ETag, Is.EqualTo("W/\"e1\""));
        Assert.That(campusesBefore, Is.Not.Null);
        Assert.That(campusesBefore!.Value.Single().Id, Is.EqualTo("campus-ictu"));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.That(await store.GetRoomDetailAsync("r1", "campus-ictu"), Is.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Null);
    }

    [Test]
    public async Task TouchRoomDetailAsync_ExtendsExpiryAndRemoveDeletesAllCampuses()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        await store.SetRoomDetailAsync("r1", "campus-a", CreateDetail("r1", 0.5), "W/\"a1\"", store.Generation);
        await store.SetRoomDetailAsync("r1", "campus-b", CreateDetail("r1", 2.3), "W/\"b1\"", store.Generation);

        clock.Advance(TimeSpan.FromDays(5));
        await store.TouchRoomDetailAsync("r1", "campus-a", "W/\"a2\"", store.Generation);

        clock.Advance(TimeSpan.FromDays(3));
        var refreshed = await store.GetRoomDetailAsync("r1", "campus-a");
        Assert.That(refreshed, Is.Not.Null);
        Assert.That(refreshed!.ETag, Is.EqualTo("W/\"a2\""));
        Assert.That(refreshed.Value.DistanceKm, Is.EqualTo(0.5));
        Assert.That(await store.GetRoomDetailAsync("r1", "campus-b"), Is.Null);

        await store.SetRoomDetailAsync("r1", "campus-b", CreateDetail("r1", 2.3), "W/\"b2\"", store.Generation);
        await store.RemoveRoomDetailAsync("r1");
        Assert.That(await store.GetRoomDetailAsync("r1", "campus-a"), Is.Null);
        Assert.That(await store.GetRoomDetailAsync("r1", "campus-b"), Is.Null);
    }

    [Test]
    public async Task Eviction_CapsQueriesAt5AndRoomDetailsAt50_RemovingOldestFirst()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        for (var i = 1; i <= 6; i++)
        {
            await store.SetQueryAsync($"q{i}", CreatePage($"room-{i}"), null, store.Generation);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.That(await store.GetQueryAsync("q1"), Is.Null);
        for (var i = 2; i <= 6; i++)
        {
            Assert.That(await store.GetQueryAsync($"q{i}"), Is.Not.Null, $"Expected q{i} to remain cached.");
        }

        for (var i = 1; i <= 51; i++)
        {
            await store.SetRoomDetailAsync($"r{i}", "campus-ictu", CreateDetail($"r{i}", i), $"W/\"e{i}\"", store.Generation);
            clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.That(await store.GetRoomDetailAsync("r1", "campus-ictu"), Is.Null);
        for (var i = 2; i <= 51; i++)
        {
            Assert.That(await store.GetRoomDetailAsync($"r{i}", "campus-ictu"), Is.Not.Null, $"Expected r{i} to remain cached.");
        }
    }

    [Test]
    public async Task NewStoreInstanceOnSameFile_PersistsQueriesDetailsAndCampuses()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var first = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        await first.SetQueryAsync("q-ictu", CreatePage("r1"), null, first.Generation);
        await first.SetRoomDetailAsync("r1", "campus-ictu", CreateDetail("r1", 0.8), "W/\"etag1\"", first.Generation);
        await first.SetCampusesAsync([new CampusDto("campus-ictu", "ICTU", "ICTU", 21.5851, 105.8066, true)], first.Generation);

        var reopened = new SqliteCacheStore(new CacheOptions(_dbPath), clock);
        Assert.That((await reopened.GetQueryAsync("q-ictu"))?.Value.Items.Single().Id, Is.EqualTo("r1"));
        Assert.That((await reopened.GetRoomDetailAsync("r1", "campus-ictu"))?.ETag, Is.EqualTo("W/\"etag1\""));
        Assert.That((await reopened.GetCampusesAsync())?.Value.Single().ShortName, Is.EqualTo("ICTU"));
    }

    [Test]
    public async Task CorruptFileAndUnwritableDirectory_DoNotThrowAndRecreateValidDatabase()
    {
        var logger = new RecordingLogger<SqliteCacheStore>();
        await File.WriteAllBytesAsync(_dbPath, Encoding.UTF8.GetBytes("not a sqlite database at all"));

        var store = new SqliteCacheStore(new CacheOptions(_dbPath), TimeProvider.System, logger);
        Assert.That(await store.GetQueryAsync("q1"), Is.Null);

        await store.SetQueryAsync("q1", CreatePage("r1"), null, store.Generation);
        Assert.That((await store.GetQueryAsync("q1"))?.Value.Items.Single().Id, Is.EqualTo("r1"));

        // Passing an existing file path as parent directory guarantees open/create failure without throwing.
        var blockingFile = Path.Combine(_tempDir, "not-a-directory");
        await File.WriteAllTextAsync(blockingFile, "lock");
        var unwritableStore = new SqliteCacheStore(new CacheOptions(Path.Combine(blockingFile, "cache.db3")), TimeProvider.System, logger);

        Assert.DoesNotThrowAsync(async () =>
        {
            Assert.That(await unwritableStore.GetQueryAsync("q1"), Is.Null);
            await unwritableStore.SetQueryAsync("q1", CreatePage("r1"), null, unwritableStore.Generation);
            await unwritableStore.SetRoomDetailAsync("r1", "c1", CreateDetail("r1", 1.0), null, unwritableStore.Generation);
            await unwritableStore.SetCampusesAsync([new CampusDto("c1", "ICTU", "ICTU", 21.5, 105.8, true)], unwritableStore.Generation);
            await unwritableStore.ClearAsync();
        });
        Assert.That(logger.Entries, Is.Not.Empty);
    }

    [Test]
    public async Task ClearAsync_WipesEntriesIncrementsGenerationAndSkipsStaleWrites()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var store = new SqliteCacheStore(new CacheOptions(_dbPath), clock);

        var staleGen = store.Generation;
        await store.SetQueryAsync("q1", CreatePage("r1"), null, staleGen);
        await store.SetRoomDetailAsync("r1", "c1", CreateDetail("r1", 0.5), "W/\"1\"", staleGen);
        await store.SetCampusesAsync([new CampusDto("c1", "ICTU", "ICTU", 21.5, 105.8, true)], staleGen);

        await store.ClearAsync();

        Assert.That(store.Generation, Is.GreaterThan(staleGen));
        Assert.That(await store.GetQueryAsync("q1"), Is.Null);
        Assert.That(await store.GetRoomDetailAsync("r1", "c1"), Is.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Null);

        await store.SetQueryAsync("q2", CreatePage("r2"), null, staleGen);
        await store.SetRoomDetailAsync("r2", "c1", CreateDetail("r2", 0.7), "W/\"2\"", staleGen);
        await store.TouchRoomDetailAsync("r2", "c1", "W/\"3\"", staleGen);
        await store.SetCampusesAsync([new CampusDto("c1", "ICTU", "ICTU", 21.5, 105.8, true)], staleGen);

        Assert.That(await store.GetQueryAsync("q2"), Is.Null);
        Assert.That(await store.GetRoomDetailAsync("r2", "c1"), Is.Null);
        Assert.That(await store.GetCampusesAsync(), Is.Null);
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

    private static RoomDetailDto CreateDetail(string id, double distanceKm) => new(
        Id: id,
        Title: "Room " + id,
        Description: "Quiet room",
        RoomType: RoomType.BoardingRoom,
        Status: ListingStatus.Available,
        IsVerified: true,
        MonthlyRentVnd: 1_500_000,
        DepositVnd: 1_500_000,
        AreaM2: 18,
        MaxOccupants: 2,
        Furnishing: Furnishing.Full,
        AvailableFrom: new DateOnly(2026, 12, 1),
        Address: new AddressDto("Ngõ Z115", "Quyết Thắng", "Thái Nguyên"),
        Location: new GeoPointDto(21.5851, 105.8066),
        DistanceKm: distanceKm,
        Utilities: new UtilitiesView(3500, 50000, WaterPriceUnit.PerPerson, 0, null, null, 1_750_000),
        Amenities: [Amenity.Wifi],
        Safety: new SafetyDto(4, false, []),
        HouseRules: null,
        Photos: Array.Empty<PhotoDto>(),
        Landlord: new LandlordContactDto("l1", "Seed Landlord", true, new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), null, null),
        IsFavourite: false,
        PublishedAtUtc: new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
        LastUpdatedAtUtc: new DateTime(2026, 11, 2, 0, 0, 0, DateTimeKind.Utc));

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add(formatter(state, exception));
    }
}
