using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class SqliteSavedSearchRepositoryTests
{
    private static readonly DateTime FixedNow = new(2026, 11, 20, 8, 0, 0, DateTimeKind.Utc);
    private SqliteDbContext _dbContext = null!;
    private SqliteSavedSearchRepository _repository = null!;

    [OneTimeSetUp]
    public void InitSqlite() => SQLitePCL.Batteries_V2.Init();

    [SetUp]
    public void SetUp()
    {
        _dbContext = new SqliteDbContext(new SqliteSettings { ConnectionString = "Data Source=:memory:" });
        var conn = _dbContext.CreateOpenConnection();
        SeedUser(conn, "user-1");
        SeedUser(conn, "user-2");
        _repository = new SqliteSavedSearchRepository(_dbContext);
    }

    [TearDown]
    public void TearDown() => _dbContext.Dispose();

    private static void SeedUser(SqliteConnection conn, string userId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Users (Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount, CreatedAtUtc, UpdatedAtUtc, SelectedCampusId, PreferredLanguage, Version)
            VALUES (@id, @email, @norm, 'Student', 'Student', 'Local', 1, 0, '2026-11-15T08:00:00.0000000Z', '2026-11-15T08:00:00.0000000Z', 'ICTU', 'en', 1);
            """;
        cmd.Parameters.AddWithValue("@id", userId);
        cmd.Parameters.AddWithValue("@email", userId + "@ictu.edu.vn");
        cmd.Parameters.AddWithValue("@norm", userId.ToUpperInvariant() + "@ICTU.EDU.VN");
        cmd.ExecuteNonQuery();
    }

    private static SavedSearch BuildSavedSearch(string id, string userId, string name)
    {
        var polygon = new GeoPolygon(
        [
            new GeoPoint(21.580, 105.800),
            new GeoPoint(21.580, 105.810),
            new GeoPoint(21.590, 105.810)
        ]);
        var criteria = new SavedSearchCriteria(
            "ICTU",
            1_000_000,
            2_500_000,
            15.0,
            30.0,
            new[] { RoomType.BoardingRoom, RoomType.MiniApartment },
            2.5,
            "price_asc",
            polygon);

        return SavedSearch.Create(id, userId, name, criteria, AlertState.Active, FixedNow);
    }

    [Test]
    public async Task AddAndList_RoundTripsCriteriaPolygonAndAlertState()
    {
        var item = BuildSavedSearch("ss-1", "user-1", "Near ICTU");
        await _repository.AddAsync(item);

        var list = await _repository.ListByUserIdAsync("user-1");

        Assert.That(list, Has.Count.EqualTo(1));
        var loaded = list[0];
        Assert.Multiple(() =>
        {
            Assert.That(loaded.Id, Is.EqualTo("ss-1"));
            Assert.That(loaded.Name, Is.EqualTo("Near ICTU"));
            Assert.That(loaded.AlertState, Is.EqualTo(AlertState.Active));
            Assert.That(loaded.Criteria.CampusId, Is.EqualTo("ICTU"));
            Assert.That(loaded.Criteria.MinRentVnd, Is.EqualTo(1_000_000));
            Assert.That(loaded.Criteria.MaxRentVnd, Is.EqualTo(2_500_000));
            Assert.That(loaded.Criteria.RoomTypes, Is.EquivalentTo(new[] { RoomType.BoardingRoom, RoomType.MiniApartment }));
            Assert.That(loaded.Criteria.Polygon, Is.Not.Null);
            Assert.That(loaded.Criteria.Polygon!.Vertices, Has.Count.EqualTo(3));
            Assert.That(loaded.Version, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetOwnedById_OtherUser_ReturnsNull()
    {
        await _repository.AddAsync(BuildSavedSearch("ss-1", "user-1", "Mine"));

        var owned = await _repository.GetOwnedByIdAsync("ss-1", "user-1");
        var other = await _repository.GetOwnedByIdAsync("ss-1", "user-2");

        Assert.Multiple(() =>
        {
            Assert.That(owned, Is.Not.Null);
            Assert.That(other, Is.Null);
        });
    }

    [Test]
    public async Task Add_DuplicateNameForSameUser_ThrowsConcurrencyConflict()
    {
        await _repository.AddAsync(BuildSavedSearch("ss-1", "user-1", "SameName"));

        await Assert.ThatAsync(
            async () => await _repository.AddAsync(BuildSavedSearch("ss-2", "user-1", "SameName")),
            Throws.TypeOf<ConcurrencyConflictException>());
    }

    [Test]
    public async Task Update_StaleVersion_ThrowsConcurrencyConflict()
    {
        var saved = BuildSavedSearch("ss-1", "user-1", "First");
        await _repository.AddAsync(saved);
        saved.SetAlertState(AlertState.Paused, FixedNow.AddMinutes(5));

        await Assert.ThatAsync(
            async () => await _repository.UpdateAsync(saved, expectedVersion: 99),
            Throws.TypeOf<ConcurrencyConflictException>());
    }

    [Test]
    public async Task DeleteOwned_EnforcesOwnershipAndCascadesAlertLogs()
    {
        var saved = BuildSavedSearch("ss-1", "user-1", "ToDelete");
        await _repository.AddAsync(saved);

        var conn = _dbContext.CreateOpenConnection();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO Rooms (
                    Id, LandlordId, Title, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                    AddressLine, Ward, District, Latitude, Longitude, Status, LastUpdatedAtUtc, CreatedAtUtc
                ) VALUES (
                    'room-1', 'user-2', 'Phòng test', 'BoardingRoom', 1800000, 1800000, 20.0,
                    'Ngõ 1', 'Tân Thịnh', 'TP. Thái Nguyên', 21.585, 105.807, 'Available',
                    '2026-11-20T08:00:00.0000000Z', '2026-11-20T08:00:00.0000000Z'
                );
                INSERT INTO SavedSearchAlertLogs (SavedSearchId, RoomId, WasPushed, LocalDate, CreatedAtUtc)
                VALUES ('ss-1', 'room-1', 1, '2026-11-20', '2026-11-20T08:00:00.0000000Z');
                """;
            cmd.ExecuteNonQuery();
        }

        Assert.That(await _repository.DeleteOwnedAsync("ss-1", "user-2"), Is.False);
        Assert.That(await _repository.DeleteOwnedAsync("ss-1", "user-1"), Is.True);
        Assert.That(await _repository.GetOwnedByIdAsync("ss-1", "user-1"), Is.Null);

        using var checkCmd = conn.CreateCommand();
        checkCmd.CommandText = "SELECT COUNT(1) FROM SavedSearchAlertLogs WHERE SavedSearchId = 'ss-1';";
        var remainingLogs = Convert.ToInt64(checkCmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(remainingLogs, Is.Zero);
    }
}
