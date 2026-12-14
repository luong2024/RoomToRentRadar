using Microsoft.Extensions.DependencyInjection;
using RoomToRentRadar.Datastore.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Transactions;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// M2 / M3 / ADR-002: SQLite schema, seed and repositories for <c>Rooms</c> and <c>Campuses</c>.
/// </summary>
[TestFixture]
public class SqliteRoomRepositoryTests
{
    private static readonly SqliteSettings InMemorySettings = new() { ConnectionString = "Data Source=:memory:" };

    [Test]
    public async Task Schema_ContainsCampusesTableWithSeededReferenceData()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        using var connection = dbContext.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, IsDefault FROM Campuses ORDER BY SortOrder;";

        var ids = new List<string>();
        long defaultCount = 0;
        using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetString(0));
            defaultCount += reader.GetInt64(1);
        }

        Assert.Multiple(() =>
        {
            Assert.That(ids, Is.EquivalentTo(new[] { "ICTU", "TNUS", "SFL", "TUEBA", "TUAF", "TNUE", "TUMP", "TNUT" }));
            Assert.That(defaultCount, Is.EqualTo(1), "BR-CMP-01: đúng một cơ sở mặc định");
        });
    }

    [Test]
    public void Schema_ContainsEveryErd44ColumnOfRooms()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        using var connection = dbContext.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(Rooms);";

        var columns = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        Assert.That(columns, Is.SupersetOf(new[]
        {
            "Id", "LandlordId", "Title", "Description", "RoomType", "MonthlyRentVnd", "DepositVnd", "AreaM2",
            "MaxOccupants", "Furnishing", "AvailableFrom", "AddressLine", "Ward", "District", "Latitude", "Longitude",
            "ElectricityPriceVndPerKwh", "WaterPriceVnd", "WaterPriceUnit", "InternetFeeVnd", "ParkingFeeVnd",
            "OtherFeesNote", "Status", "StatusReason", "NeedsReReview", "IsSafetyVerified", "VerifiedAtUtc",
            "VerifiedByUserId", "PublishedAtUtc", "LastUpdatedAtUtc", "CreatedAtUtc", "Version",
            "ProvinceId", "WardId", "HamletId", "StreetName"
        }));

        Assert.That(columns, Is.Not.Contain("ConcurrencyToken"),
            "ConcurrencyToken là Version.ToString() (ERD §1) — không được lưu thành cột riêng.");
    }

    [Test]
    public void CreateOpenConnection_FileDatabaseAndInMemoryDatabase_HaveForeignKeysEnabled()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rtrr-fk-{Guid.NewGuid():N}.db");
        try
        {
            using (var fileContext = new SqliteDbContext(new SqliteSettings { ConnectionString = $"Data Source={path}" }))
            using (var fileConnection = fileContext.CreateOpenConnection())
            {
                Assert.That(ReadScalar(fileConnection, "PRAGMA foreign_keys;"), Is.EqualTo(1),
                    "File database phải bật khoá ngoại.");
            }

            using (var memoryContext = new SqliteDbContext(InMemorySettings))
            using (var memoryConnection = memoryContext.CreateOpenConnection())
            {
                Assert.That(ReadScalar(memoryConnection, "PRAGMA foreign_keys;"), Is.EqualTo(1),
                    "In-memory database phải bật khoá ngoại.");
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Test]
    public void InsertRefreshToken_ForMissingUser_FailsWithForeignKeyViolation()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        using var connection = dbContext.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO UserRefreshTokens (TokenHash, UserId, JwtId, CreatedAtUtc, ExpiresAtUtc)
            VALUES (@tokenHash, @userId, @jwtId, @createdAtUtc, @expiresAtUtc);
            """;
        command.Parameters.AddWithValue("@tokenHash", "orphan-token-hash");
        command.Parameters.AddWithValue("@userId", "user-khong-ton-tai");
        command.Parameters.AddWithValue("@jwtId", "jti-orphan");
        command.Parameters.AddWithValue("@createdAtUtc", "2026-11-15T08:00:00.0000000Z");
        command.Parameters.AddWithValue("@expiresAtUtc", "2026-11-22T08:00:00.0000000Z");

        var exception = Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(
            async () => await command.ExecuteNonQueryAsync());

        Assert.That(exception!.SqliteErrorCode, Is.EqualTo(19),
            "SQLITE_CONSTRAINT: refresh token phải tham chiếu một Users row tồn tại.");
    }

    [Test]
    public void CreateOpenConnection_SecondContextOnSameFile_RunsNoMigrationAndKeepsSeed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rtrr-reopen-{Guid.NewGuid():N}.db");
        try
        {
            var settings = new SqliteSettings { ConnectionString = $"Data Source={path}" };

            using (var first = new SqliteDbContext(settings))
            using (var firstConnection = first.CreateOpenConnection())
            {
                Assert.Multiple(() =>
                {
                    Assert.That(ReadScalar(firstConnection, "PRAGMA user_version;"), Is.EqualTo(SqliteMigrator.LoadEmbedded().Max(script => script.Version)));
                    Assert.That(ReadScalar(firstConnection, "SELECT COUNT(1) FROM Campuses;"), Is.EqualTo(8));
                });
            }

            using var second = new SqliteDbContext(settings);
            using var secondConnection = second.CreateOpenConnection();
            Assert.Multiple(() =>
            {
                Assert.That(ReadScalar(secondConnection, "PRAGMA user_version;"), Is.EqualTo(SqliteMigrator.LoadEmbedded().Max(script => script.Version)),
                    "Mở lại file không được chạy lại migration.");
                Assert.That(ReadScalar(secondConnection, "SELECT COUNT(1) FROM Campuses;"), Is.EqualTo(8),
                    "Seed Campuses phải giữ nguyên khi mở lại file.");
            });
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Test]
    public async Task RoomSeed_IsGatedBySeedDemoRoomsFlag()
    {
        using var withoutDemo = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = false
        });
        using var connection = withoutDemo.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(1) FROM Rooms;";

        var count = Convert.ToInt64(await command.ExecuteScalarAsync());

        Assert.That(count, Is.Zero, "H4: seed demo chỉ chạy khi SeedDemoRooms = true");
    }

    [Test]
    public void SeedDemoRooms_HasFiveAvailableOnePendingOneRentedOneRejected()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true
        });
        using var connection = dbContext.CreateOpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Status, COUNT(1) FROM Rooms GROUP BY Status;";

        var byStatus = new Dictionary<string, long>(StringComparer.Ordinal);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            byStatus[reader.GetString(0)] = reader.GetInt64(1);
        }

        Assert.Multiple(() =>
        {
            Assert.That(byStatus.GetValueOrDefault("Available"), Is.EqualTo(5));
            Assert.That(byStatus.GetValueOrDefault("PendingReview"), Is.EqualTo(1));
            Assert.That(byStatus.GetValueOrDefault("Rented"), Is.EqualTo(1));
            Assert.That(byStatus.GetValueOrDefault("Rejected"), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task GetByIdAsync_SeededRoom_RoundTripsEveryMappedField()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true
        });
        IRoomRepository repository = new SqliteRoomRepository(dbContext);

        var room = await repository.GetByIdAsync("seed-z115");

        Assert.That(room, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(room!.Title, Is.EqualTo("Phòng trọ Sinh viên Z115"));
            Assert.That(room.RoomType, Is.EqualTo(RoomType.BoardingRoom));
            Assert.That(room.MonthlyRentVnd, Is.EqualTo(1_500_000L));
            Assert.That(room.AreaM2, Is.EqualTo(18.0));
            Assert.That(room.Latitude, Is.EqualTo(21.5875));
            Assert.That(room.Longitude, Is.EqualTo(105.8080));
            Assert.That(room.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(room.VerifiedAtUtc, Is.Not.Null);
            Assert.That(room.Version, Is.GreaterThanOrEqualTo(1));
            Assert.That(room.ConcurrencyToken, Is.EqualTo(room.Version.ToString()));
        });
    }

    [Test]
    public async Task AddAsync_ThenGetByIdAsync_RoundTripsNewRoom()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        var room = NewRoom("room-new");

        await repository.AddAsync(room);
        var found = await repository.GetByIdAsync("room-new");

        Assert.That(found, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(found!.Title, Is.EqualTo(room.Title));
            Assert.That(found.MonthlyRentVnd, Is.EqualTo(room.MonthlyRentVnd));
            Assert.That(found.Status, Is.EqualTo(ListingStatus.PendingReview));
            Assert.That(found.CreatedAtUtc, Is.EqualTo(room.CreatedAtUtc));
        });
    }

    [Test]
    public async Task AddAsync_ThenGetByIdAsync_RoundTripsCatalogAddressAndJoinsNames()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        var room = CatalogRoom("room-catalog-address");

        await repository.AddAsync(room);
        var found = await repository.GetByIdAsync("room-catalog-address");

        Assert.That(found, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(found!.ProvinceId, Is.EqualTo("19"));
            Assert.That(found.WardId, Is.EqualTo("05455"));
            Assert.That(found.HamletId, Is.EqualTo("05455-STR-Z115"));
            Assert.That(found.StreetName, Is.EqualTo("Z115"));
            Assert.That(found.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"),
                "BR-ADDR-03: display names come from the joined catalog, not the caller.");
            Assert.That(found.WardName, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(found.HamletName, Is.EqualTo("Đường Z115"));
        });
    }

    [Test]
    public async Task GetByIdAsync_LegacyRoomWithoutCatalogIds_LoadsNullNames()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        var room = NewRoom("room-legacy-address");

        await repository.AddAsync(room);
        var found = await repository.GetByIdAsync("room-legacy-address");

        Assert.That(found, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(found!.ProvinceId, Is.Null);
            Assert.That(found.ProvinceName, Is.Null);
            Assert.That(found.WardId, Is.Null);
            Assert.That(found.WardName, Is.Null);
            Assert.That(found.HamletId, Is.Null);
            Assert.That(found.HamletName, Is.Null);
            Assert.That(found.StreetName, Is.Null);
        });
    }

    [Test]
    public async Task ListByLandlordAsync_CatalogRoom_IncludesJoinedNames()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        await repository.AddAsync(CatalogRoom("room-list-catalog"));

        var page = await repository.ListByLandlordAsync("landlord-catalog", status: null, pageNumber: 1, pageSize: 20);

        Assert.That(page.Items, Has.Count.EqualTo(1));
        var item = page.Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(item.Room.ProvinceName, Is.EqualTo("Tỉnh Thái Nguyên"));
            Assert.That(item.Room.WardName, Is.EqualTo("Phường Quyết Thắng"));
            Assert.That(item.Room.HamletName, Is.EqualTo("Đường Z115"));
            Assert.That(item.Room.StreetName, Is.EqualTo("Z115"));
        });
    }

    [Test]
    public async Task UpdateAsync_WithStaleVersion_ThrowsConcurrencyConflictException()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        var room = NewRoom("room-concurrent");
        await repository.AddAsync(room);

        var stale = (await repository.GetByIdAsync("room-concurrent"))!;
        var fresh = (await repository.GetByIdAsync("room-concurrent"))!;
        fresh.Approve(DateTime.UtcNow);
        await repository.UpdateAsync(fresh);

        await Assert.ThatAsync(
            async () => await repository.UpdateAsync(stale),
            Throws.TypeOf<ConcurrencyConflictException>());
    }

    [Test]
    public async Task UpdateAsync_AfterMultipleTransitions_PersistsFinalStateWithoutFalseConflict()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        await repository.AddAsync(NewRoom("room-multi"));

        var loaded = (await repository.GetByIdAsync("room-multi"))!;
        loaded.Approve(DateTime.UtcNow);
        loaded.MarkRented();

        await repository.UpdateAsync(loaded);

        var stored = await repository.GetByIdAsync("room-multi");
        Assert.Multiple(() =>
        {
            Assert.That(stored!.Status, Is.EqualTo(ListingStatus.Rented));
            Assert.That(stored.Version, Is.EqualTo(3), "1 lần load + 2 transition → version 3");
        });
    }

    [Test]
    public async Task UpdateAsync_WithoutStateChange_DoesNotConflict()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        await repository.AddAsync(NewRoom("room-noop"));

        var loaded = (await repository.GetByIdAsync("room-noop"))!;
        await repository.UpdateAsync(loaded);

        var stored = await repository.GetByIdAsync("room-noop");
        Assert.That(stored!.Version, Is.EqualTo(1));
    }

    [Test]
    public async Task GetByIdAsync_UnknownId_ReturnsNull()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);

        Assert.That(await repository.GetByIdAsync("does-not-exist"), Is.Null);
    }

    [Test]
    public async Task AddAsync_NullRoom_ThrowsArgumentNullException()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);

        await Assert.ThatAsync(
            async () => await repository.AddAsync(null!),
            Throws.TypeOf<ArgumentNullException>());
    }

    [Test]
    public async Task CampusRepository_ReturnsSeededIctuAsDefault()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        ICampusRepository repository = new SqliteCampusRepository(dbContext);

        var defaultCampus = await repository.GetDefaultCampusAsync();
        var byId = await repository.GetByIdAsync("ICTU");
        var all = await repository.GetAllAsync();

        Assert.Multiple(() =>
        {
            Assert.That(defaultCampus, Is.Not.Null);
            Assert.That(defaultCampus!.Id, Is.EqualTo("ICTU"));
            Assert.That(defaultCampus.Latitude, Is.EqualTo(21.5851));
            Assert.That(defaultCampus.Longitude, Is.EqualTo(105.8066));
            Assert.That(byId?.ShortName, Is.EqualTo("ICTU"));
            Assert.That(all, Has.Count.EqualTo(8));
        });
    }

    [Test]
    public async Task SearchReadModel_ReturnsOnlyAvailableRoomsWithinFilters()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true
        });
        IRoomSearchReadModel readModel = new SqliteRoomSearchReadModel(dbContext);

        var candidates = await readModel.QueryCandidatesAsync(new RoomSearchQueryFilter(
            MinRentVnd: 1_000_000L,
            MaxRentVnd: 3_000_000L,
            MinAreaM2: 10,
            MaxAreaM2: 30,
            RoomTypes: new[] { RoomType.BoardingRoom },
            MinLat: null,
            MaxLat: null,
            MinLng: null,
            MaxLng: null));

        Assert.That(candidates, Is.Not.Empty);
        Assert.Multiple(() =>
        {
            Assert.That(candidates.Select(candidate => candidate.Status), Is.All.EqualTo(ListingStatus.Available));
            Assert.That(candidates.Select(candidate => candidate.RoomType), Is.All.EqualTo(RoomType.BoardingRoom));
            Assert.That(candidates.Select(candidate => candidate.MonthlyRentVnd), Is.All.InRange(1_000_000L, 3_000_000L));
            Assert.That(candidates.Select(candidate => candidate.AreaM2), Is.All.InRange(10.0, 30.0));
            Assert.That(candidates.Select(candidate => candidate.IsVerified), Is.All.True);
        });
    }

    [Test]
    public async Task SearchReadModel_WithBoundingBox_ExcludesRoomsOutsideBox()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true
        });
        IRoomSearchReadModel readModel = new SqliteRoomSearchReadModel(dbContext);

        var candidates = await readModel.QueryCandidatesAsync(new RoomSearchQueryFilter(
            null, null, null, null, null,
            MinLat: 21.5840, MaxLat: 21.5890, MinLng: 105.8050, MaxLng: 105.8090));

        Assert.That(candidates, Is.Not.Empty);
        Assert.That(candidates.Select(candidate => candidate.Id), Is.EquivalentTo(new[] { "seed-z115" }));
    }

    [Test]
    public async Task SearchReadModel_ExcludesRoomsWhoseLandlordIsNotVerified()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true
        });
        IRoomSearchReadModel readModel = new SqliteRoomSearchReadModel(dbContext);
        var filter = new RoomSearchQueryFilter(null, null, null, null, null, null, null, null, null);

        var before = await readModel.QueryCandidatesAsync(filter);
        Assert.That(before, Is.Not.Empty, "Seed phải có landlord verified để phòng demo hiển thị.");

        // Không dispose: với DB :memory: đây là connection keep-alive dùng chung của SqliteDbContext.
        var connection = dbContext.CreateOpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE Users SET IsVerified = 0 WHERE Id = 'seed-landlord';";
            command.ExecuteNonQuery();
        }

        var after = await readModel.QueryCandidatesAsync(filter);

        Assert.That(after, Is.Empty,
            "BR-LST-06: landlord chưa verified thì mọi phòng của họ phải bị loại khỏi tìm kiếm.");
    }

    [Test]
    public void DependencyInjection_AddSqliteDatastore_RegistersRoomsAndCampusesPorts()
    {
        var services = new ServiceCollection();
        services.AddSqliteDatastore(InMemorySettings);

        Assert.Multiple(() =>
        {
            Assert.That(
                services.Single(d => d.ServiceType == typeof(IRoomRepository)).ImplementationType,
                Is.EqualTo(typeof(SqliteRoomRepository)));
            Assert.That(
                services.Single(d => d.ServiceType == typeof(IRoomPhotoRepository)).ImplementationType,
                Is.EqualTo(typeof(SqliteRoomPhotoRepository)),
                "US08 cần repository ảnh (ERD §4.8).");
            Assert.That(
                services.Single(d => d.ServiceType == typeof(IUnitOfWork)).ImplementationType,
                Is.EqualTo(typeof(SqliteUnitOfWork)),
                "US08 cần unit of work để room + photos commit nguyên tử.");
            Assert.That(
                services.Single(d => d.ServiceType == typeof(ICampusRepository)).ImplementationType,
                Is.EqualTo(typeof(SqliteCampusRepository)));
            Assert.That(
                services.Single(d => d.ServiceType == typeof(IRoomSearchReadModel)).ImplementationType,
                Is.EqualTo(typeof(SqliteRoomSearchReadModel)));
        });
    }

    [Test]
    public async Task AddAsync_ThenApproveThenUpdateAsync_PreservesEveryFieldAndStampsNewStatus()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        var original = FullyPopulatedRoom("room-full-roundtrip");

        await repository.AddAsync(original);
        var stored = (await repository.GetByIdAsync(original.Id))!;
        AssertSavedFields(stored, original);

        var verifiedAtUtc = new DateTime(2026, 11, 20, 10, 15, 0, DateTimeKind.Utc);
        stored.Approve(verifiedAtUtc);
        await repository.UpdateAsync(stored);

        var reloaded = (await repository.GetByIdAsync(original.Id))!;
        Assert.That(reloaded.Version, Is.EqualTo(original.Version + 1));
        Assert.That(reloaded.ConcurrencyToken, Is.EqualTo(reloaded.Version.ToString()));

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.Status, Is.EqualTo(ListingStatus.Available));
            Assert.That(reloaded.VerifiedAtUtc, Is.EqualTo(verifiedAtUtc));
            Assert.That(reloaded.PublishedAtUtc, Is.EqualTo(verifiedAtUtc),
                "the original PublishedAtUtc is preserved because only Available rows carry one (BR-LST-04/06)");
            Assert.That(reloaded.StatusReason, Is.Null, "Approve() clears the review reason");
            Assert.That(reloaded.NeedsReReview, Is.False, "Approve() clears the re-review flag");
        });

        // Every immutable descriptior field must still match the row that was inserted.
        AssertSavedFields(reloaded, original);

        Assert.Multiple(() =>
        {
            Assert.That(reloaded.CreatedAtUtc, Is.EqualTo(original.CreatedAtUtc), "CreatedAtUtc is immutable");
            Assert.That(reloaded.LastUpdatedAtUtc, Is.GreaterThan(original.LastUpdatedAtUtc));
        });
    }

    private static void AssertSavedFields(Room actual, Room expected)
    {
        Assert.Multiple(() =>
        {
            Assert.That(actual.Id, Is.EqualTo(expected.Id));
            Assert.That(actual.LandlordId, Is.EqualTo(expected.LandlordId));
            Assert.That(actual.Title, Is.EqualTo(expected.Title));
            Assert.That(actual.Description, Is.EqualTo(expected.Description));
            Assert.That(actual.RoomType, Is.EqualTo(expected.RoomType));
            Assert.That(actual.MonthlyRentVnd, Is.EqualTo(expected.MonthlyRentVnd));
            Assert.That(actual.DepositVnd, Is.EqualTo(expected.DepositVnd));
            Assert.That(actual.AreaM2, Is.EqualTo(expected.AreaM2));
            Assert.That(actual.MaxOccupants, Is.EqualTo(expected.MaxOccupants));
            Assert.That(actual.Furnishing, Is.EqualTo(expected.Furnishing));
            Assert.That(actual.AvailableFrom, Is.EqualTo(expected.AvailableFrom));
            Assert.That(actual.AddressLine, Is.EqualTo(expected.AddressLine));
            Assert.That(actual.Ward, Is.EqualTo(expected.Ward));
            Assert.That(actual.District, Is.EqualTo(expected.District));
            Assert.That(actual.Latitude, Is.EqualTo(expected.Latitude));
            Assert.That(actual.Longitude, Is.EqualTo(expected.Longitude));
            Assert.That(actual.ElectricityPriceVndPerKwh, Is.EqualTo(expected.ElectricityPriceVndPerKwh));
            Assert.That(actual.WaterPriceVnd, Is.EqualTo(expected.WaterPriceVnd));
            Assert.That(actual.WaterPriceUnit, Is.EqualTo(expected.WaterPriceUnit));
            Assert.That(actual.InternetFeeVnd, Is.EqualTo(expected.InternetFeeVnd));
            Assert.That(actual.ParkingFeeVnd, Is.EqualTo(expected.ParkingFeeVnd));
            Assert.That(actual.OtherFeesNote, Is.EqualTo(expected.OtherFeesNote));
            // NeedsReReview is asserted per call site: Approve()/Reject()/Suspend() now clear it (T08.4),
            // so it is not an immutable descriptor field.
            Assert.That(actual.IsSafetyVerified, Is.EqualTo(expected.IsSafetyVerified));
            Assert.That(actual.VerifiedByUserId, Is.EqualTo(expected.VerifiedByUserId));
            Assert.That(actual.CreatedAtUtc, Is.EqualTo(expected.CreatedAtUtc));
        });
    }

    private static Room FullyPopulatedRoom(string id) => Room.Reconstitute(
        id: id,
        landlordId: "landlord-full",
        title: "Phòng đầy đủ trường SQLite",
        roomType: RoomType.WholeHouse,
        monthlyRentVnd: 4_200_000L,
        depositVnd: 8_400_000L,
        areaM2: 42.5,
        addressLine: "Số 18, ngõ 4",
        ward: "Quang Trung",
        district: "TP. Thái Nguyên",
        latitude: 21.5823,
        longitude: 105.8141,
        status: ListingStatus.PendingReview,
        createdAtUtc: new DateTime(2026, 10, 1, 7, 0, 0, DateTimeKind.Utc),
        lastUpdatedAtUtc: new DateTime(2026, 10, 5, 8, 30, 0, DateTimeKind.Utc),
        version: 3,
        description: "Nhà nguyên căn có sân, đủ nội thất, gần ĐH Kinh tế.",
        maxOccupants: 5,
        furnishing: "Full",
        availableFrom: new DateOnly(2026, 12, 1),
        electricityPriceVndPerKwh: 3_800L,
        waterPriceVnd: 70_000L,
        waterPriceUnit: "PerPerson",
        internetFeeVnd: 120_000L,
        parkingFeeVnd: 60_000L,
        otherFeesNote: "Phí rác 25.000 đ/tháng",
        statusReason: "Cần bổ sung ảnh thực tế (BR-LST-04).",
        needsReReview: true,
        isSafetyVerified: true,
        verifiedAtUtc: null,
        verifiedByUserId: "admin-full",
        publishedAtUtc: null);

    [Test]
    public async Task AddAsync_DuplicatePrimaryKey_ThrowsDomainValidationExceptionWithDuplicateCode()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        IRoomRepository repository = new SqliteRoomRepository(dbContext);
        await repository.AddAsync(NewRoom("room-dup"));

        await Assert.ThatAsync(
            async () => await repository.AddAsync(NewRoom("room-dup")),
            Throws.TypeOf<DomainValidationException>()
                .With.Property("ErrorCode").EqualTo("DUPLICATE_ROOM"));
    }

    [Test]
    public async Task CampusRepository_GetByIdAsync_UnknownId_ReturnsNull()
    {
        using var dbContext = new SqliteDbContext(InMemorySettings);
        ICampusRepository repository = new SqliteCampusRepository(dbContext);

        Assert.That(await repository.GetByIdAsync("KHONG-TON-TAI"), Is.Null);
    }

    private static long ReadScalar(Microsoft.Data.Sqlite.SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar());
    }

    private static Room NewRoom(string id) => Room.Reconstitute(
        id: id,
        landlordId: "landlord-1",
        title: "Phòng mới SQLite",
        roomType: RoomType.BoardingRoom,
        monthlyRentVnd: 1_850_000L,
        depositVnd: 1_850_000L,
        areaM2: 20.5,
        addressLine: "Tân Thịnh",
        ward: "Tân Thịnh",
        district: "TP. Thái Nguyên",
        latitude: 21.5851,
        longitude: 105.8066,
        status: ListingStatus.PendingReview,
        createdAtUtc: new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc),
        lastUpdatedAtUtc: new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc),
        version: 1);

    /// <summary>BR-ADDR-03: a room carrying catalog ids/street but no caller-supplied display names.</summary>
    private static Room CatalogRoom(string id) => Room.Reconstitute(
        id: id,
        landlordId: "landlord-catalog",
        title: "Phòng có địa chỉ catalog",
        roomType: RoomType.BoardingRoom,
        monthlyRentVnd: 2_200_000L,
        depositVnd: 2_200_000L,
        areaM2: 22.0,
        addressLine: "Đường Z115",
        ward: "Quyết Thắng",
        district: "TP. Thái Nguyên",
        latitude: 21.5875,
        longitude: 105.8080,
        status: ListingStatus.PendingReview,
        createdAtUtc: new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
        lastUpdatedAtUtc: new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc),
        version: 1,
        provinceId: "19",
        wardId: "05455",
        hamletId: "05455-STR-Z115",
        streetName: "Z115");
}
