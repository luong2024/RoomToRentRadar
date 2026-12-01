using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Ports.Models.Nearby;
using RoomToRentRadar.SqliteDataAccess;
using RoomToRentRadar.SqliteDataAccess.Repositories;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class NearbyAmenitiesCacheRepositoryTests
{
    private SqliteConnection _connection = null!;
    private AppDbContext _dbContext = null!;
    private NearbyAmenitiesCacheRepository _repository = null!;

    [SetUp]
    public async Task SetUp()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(_connection)
            .Options;
        _dbContext = new AppDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _repository = new NearbyAmenitiesCacheRepository(_dbContext);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Test]
    public async Task FindAsync_UnknownKey_ReturnsNull()
        => Assert.That(await _repository.FindAsync("nearby:unknown", CancellationToken.None), Is.Null);

    [Test]
    public async Task UpsertAsync_InsertsEntryThatCanBeReadBack()
    {
        var fetchedAt = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var entry = Entry("nearby:w3gvzmw:3:education+health", fetchedAt);

        await _repository.UpsertAsync(entry, CancellationToken.None);

        var stored = await _repository.FindAsync(entry.CacheKey, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.PayloadJson, Is.EqualTo(entry.PayloadJson));
            Assert.That(stored.GeoHash, Is.EqualTo("w3gvzmw"));
            Assert.That(stored.RadiusKm, Is.EqualTo(3d));
            Assert.That(stored.CategoryCodes, Is.EqualTo("education+health"));
            Assert.That(stored.FetchedAtUtc, Is.EqualTo(entry.FetchedAtUtc));
            Assert.That(stored.ExpiresAtUtc, Is.EqualTo(entry.ExpiresAtUtc));
            Assert.That(stored.StaleUntilUtc, Is.EqualTo(entry.StaleUntilUtc));
            Assert.That(stored.Attribution, Is.EqualTo(entry.Attribution));
        });
    }

    [Test]
    public async Task UpsertAsync_ExistingKey_UpdatesTheRowInPlace()
    {
        var key = "nearby:w3gvzmw:3:education";
        await _repository.UpsertAsync(Entry(key, DateTime.UtcNow), CancellationToken.None);
        var updated = Entry(key, DateTime.UtcNow.AddMinutes(5)) with
        {
            PayloadJson = "{\"items\":[{\"name\":\"B\"}]}"
        };

        await _repository.UpsertAsync(updated, CancellationToken.None);

        var stored = await _repository.FindAsync(key, CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(stored!.PayloadJson, Is.EqualTo(updated.PayloadJson));
            Assert.That(stored.FetchedAtUtc, Is.EqualTo(updated.FetchedAtUtc));
            Assert.That(stored.RadiusKm, Is.EqualTo(updated.RadiusKm));
        });
    }

    [Test]
    public async Task DeleteExpiredAsync_RemovesOnlyEntriesBeforeTheCutoff()
    {
        var now = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var expired = Entry("nearby:expired", now) with
        {
            ExpiresAtUtc = now.AddHours(-2),
            StaleUntilUtc = now.AddHours(-1)
        };
        var active = Entry("nearby:active", now) with
        {
            ExpiresAtUtc = now.AddHours(2),
            StaleUntilUtc = now.AddHours(3)
        };
        await _repository.UpsertAsync(expired, CancellationToken.None);
        await _repository.UpsertAsync(active, CancellationToken.None);

        await _repository.DeleteExpiredAsync(now, CancellationToken.None);

        Assert.That(await _repository.FindAsync("nearby:expired", CancellationToken.None), Is.Null);
        Assert.That(await _repository.FindAsync("nearby:active", CancellationToken.None), Is.Not.Null);
    }

    private static NearbyCacheEntry Entry(string cacheKey, DateTime fetchedAtUtc)
        => new(
            cacheKey,
            "w3gvzmw",
            3d,
            "education+health",
            "{\"items\":[]}",
            fetchedAtUtc,
            fetchedAtUtc.AddDays(30),
            fetchedAtUtc.AddDays(31),
            "Powered by Google");
}
