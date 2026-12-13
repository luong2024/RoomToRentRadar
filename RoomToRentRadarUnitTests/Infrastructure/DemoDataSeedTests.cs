using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Repositories;
using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Services;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public class DemoDataSeedTests
{
    [Test]
    public void ExtendedFlagOff_SeedDemoRoomsOn_KeepsExactlyEightCoreRoomsAndNoChildren()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true,
            SeedExtendedDemoData = false
        });
        using var conn = dbContext.CreateOpenConnection();

        Assert.Multiple(() =>
        {
            Assert.That(CountTable(conn, "Rooms"), Is.EqualTo(8));
            Assert.That(CountTable(conn, "RoomAmenities"), Is.Zero);
            Assert.That(CountTable(conn, "RoomSafetyFeatures"), Is.Zero);
            Assert.That(CountTable(conn, "HouseRuleVersions"), Is.Zero);
        });
    }

    [Test]
    public void ExtendedFlagOn_WithoutSeedDemoRooms_SeedsNothing()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = false,
            SeedExtendedDemoData = true
        });
        using var conn = dbContext.CreateOpenConnection();

        Assert.Multiple(() =>
        {
            Assert.That(CountTable(conn, "Rooms"), Is.Zero);
            Assert.That(CountTable(conn, "RoomAmenities"), Is.Zero);
            Assert.That(CountTable(conn, "RoomSafetyFeatures"), Is.Zero);
            Assert.That(CountTable(conn, "HouseRuleVersions"), Is.Zero);
            Assert.That(CountTable(conn, "Users"), Is.Zero);
        });
    }

    [Test]
    public void ExtendedFlagOn_Seeds30RoomsWithStatusMix_22Available3Rented3Pending2Rejected()
    {
        using var dbContext = CreateExtendedContext();
        using var conn = dbContext.CreateOpenConnection();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Status, COUNT(1) FROM Rooms GROUP BY Status;";
        var byStatus = new Dictionary<string, long>(StringComparer.Ordinal);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            byStatus[reader.GetString(0)] = reader.GetInt64(1);
        }

        Assert.Multiple(() =>
        {
            Assert.That(CountTable(conn, "Rooms"), Is.EqualTo(30));
            Assert.That(byStatus.GetValueOrDefault("Available"), Is.EqualTo(22));
            Assert.That(byStatus.GetValueOrDefault("Rented"), Is.EqualTo(3));
            Assert.That(byStatus.GetValueOrDefault("PendingReview"), Is.EqualTo(3));
            Assert.That(byStatus.GetValueOrDefault("Rejected"), Is.EqualTo(2));
        });
    }

    [Test]
    public void ExtendedFlagOn_CoversFourRoomTypes_AndRentBetween900kAnd4M()
    {
        using var dbContext = CreateExtendedContext();
        using var conn = dbContext.CreateOpenConnection();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT RoomType FROM Rooms;";
        var roomTypes = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                roomTypes.Add(reader.GetString(0));
            }
        }

        using var rentCmd = conn.CreateCommand();
        rentCmd.CommandText = "SELECT MIN(MonthlyRentVnd), MAX(MonthlyRentVnd) FROM Rooms;";
        using var rentReader = rentCmd.ExecuteReader();
        rentReader.Read();
        var minRent = rentReader.GetInt64(0);
        var maxRent = rentReader.GetInt64(1);

        Assert.Multiple(() =>
        {
            Assert.That(roomTypes, Is.EquivalentTo(new[]
            {
                nameof(RoomType.BoardingRoom),
                nameof(RoomType.MiniApartment),
                nameof(RoomType.WholeHouse),
                nameof(RoomType.Dormitory)
            }));
            Assert.That(minRent, Is.EqualTo(900_000L));
            Assert.That(maxRent, Is.EqualTo(4_000_000L));
        });
    }

    [Test]
    public void ExtendedFlagOn_AtLeastFourRoomsWithinTwoKmOfEachOfIctuTnutTnueTump()
    {
        var campuses = CampusSeedData.CreateCampuses().ToDictionary(c => c.Id, StringComparer.Ordinal);
        var targetCampuses = new[] { "ICTU", "TNUT", "TNUE", "TUMP" };

        using var dbContext = CreateExtendedContext();
        using var conn = dbContext.CreateOpenConnection();

        var availableRooms = new List<(string Id, double Lat, double Lng)>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id, Latitude, Longitude FROM Rooms WHERE Status = 'Available';";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            availableRooms.Add((reader.GetString(0), reader.GetDouble(1), reader.GetDouble(2)));
        }

        Assert.Multiple(() =>
        {
            foreach (var campusId in targetCampuses)
            {
                var campus = campuses[campusId];
                var nearbyCount = availableRooms.Count(r =>
                    HaversineDistanceCalculator.CalculateDistanceKm(campus.Latitude, campus.Longitude, r.Lat, r.Lng) <= 2.0);
                Assert.That(nearbyCount, Is.GreaterThanOrEqualTo(4), $"Expected >= 4 Available rooms within 2 km of {campusId}.");
            }
        });
    }

    [Test]
    public async Task ExtendedFlagOn_EveryRoom_HasAmenitiesSafetyFeaturesAndOneCurrentHouseRules()
    {
        using var dbContext = CreateExtendedContext();
        IRoomRepository repo = new SqliteRoomRepository(dbContext);
        var allEntries = DemoRoomCatalog.CreateAllEntries();

        foreach (var entry in allEntries)
        {
            var loaded = await repo.GetByIdAsync(entry.Room.Id);
            Assert.That(loaded, Is.Not.Null, $"Room '{entry.Room.Id}' should exist.");
            Assert.Multiple(() =>
            {
                Assert.That(loaded!.Amenities, Is.Not.Empty, entry.Room.Id);
                Assert.That(loaded.SafetyFeatures, Is.Not.Empty, entry.Room.Id);
                Assert.That(loaded.CurrentHouseRules, Is.Not.Null, entry.Room.Id);
            });
        }
    }

    [Test]
    public async Task ExtendedFlagOn_Demo02_HasTwoHouseRuleVersions_CurrentIsVersionTwo()
    {
        using var dbContext = CreateExtendedContext();
        using var conn = dbContext.CreateOpenConnection();

        using var countCmd = conn.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(1) FROM HouseRuleVersions WHERE RoomId = 'demo-02';";
        var versionCount = Convert.ToInt64(countCmd.ExecuteScalar());

        IRoomRepository repo = new SqliteRoomRepository(dbContext);
        var demo02 = await repo.GetByIdAsync("demo-02");

        Assert.Multiple(() =>
        {
            Assert.That(versionCount, Is.EqualTo(2));
            Assert.That(demo02, Is.Not.Null);
            Assert.That(demo02!.CurrentHouseRules, Is.Not.Null);
            Assert.That(demo02.CurrentHouseRules!.VersionNumber, Is.EqualTo(2));
            Assert.That(demo02.CurrentHouseRules.CurfewTime, Is.EqualTo("23:30"));
        });
    }

    [Test]
    public async Task ExtendedFlagOn_SafetyFeaturesConfirmedExactlyForSafetyVerifiedRooms()
    {
        using var dbContext = CreateExtendedContext();
        IRoomRepository repo = new SqliteRoomRepository(dbContext);

        foreach (var entry in DemoRoomCatalog.CreateAllEntries())
        {
            var loaded = (await repo.GetByIdAsync(entry.Room.Id))!;
            Assert.That(
                loaded.SafetyFeatures.All(sf => sf.IsConfirmed == loaded.IsSafetyVerified),
                Is.True,
                $"Room '{loaded.Id}' safety feature confirmation must match IsSafetyVerified={loaded.IsSafetyVerified}.");
        }
    }

    [Test]
    public void ExtendedFlagOn_NoRoomHasPhotos()
    {
        using var dbContext = CreateExtendedContext();
        using var conn = dbContext.CreateOpenConnection();

        Assert.That(CountTable(conn, "RoomPhotos"), Is.Zero);
    }

    [Test]
    public void Seed_RunTwiceOnFileDb_IsIdempotent_AndDoesNotResurrectDeletedAmenities()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rtr_demo_seed_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var dbPath = Path.Combine(tempDir, "demo_idempotent.db");
        var connStr = $"Data Source={dbPath}";

        try
        {
            long initialRooms;
            long initialAmenities;
            long initialSafety;
            long initialRules;
            long expectedAmenitiesAfterDelete;

            using (var firstContext = new SqliteDbContext(new SqliteSettings
            {
                ConnectionString = connStr,
                SeedDemoRooms = true,
                SeedExtendedDemoData = true
            }))
            {
                using var conn = firstContext.CreateOpenConnection();
                initialRooms = CountTable(conn, "Rooms");
                initialAmenities = CountTable(conn, "RoomAmenities");
                initialSafety = CountTable(conn, "RoomSafetyFeatures");
                initialRules = CountTable(conn, "HouseRuleVersions");

                using var deleteCmd = conn.CreateCommand();
                deleteCmd.CommandText = "DELETE FROM RoomAmenities WHERE RoomId = 'demo-01';";
                var deletedCount = deleteCmd.ExecuteNonQuery();
                Assert.That(deletedCount, Is.GreaterThan(0));
                expectedAmenitiesAfterDelete = initialAmenities - deletedCount;
            }

            using (var secondContext = new SqliteDbContext(new SqliteSettings
            {
                ConnectionString = connStr,
                SeedDemoRooms = true,
                SeedExtendedDemoData = true
            }))
            {
                using var conn = secondContext.CreateOpenConnection();

                using var demo01AmenityCmd = conn.CreateCommand();
                demo01AmenityCmd.CommandText = "SELECT COUNT(1) FROM RoomAmenities WHERE RoomId = 'demo-01';";
                var demo01Amenities = Convert.ToInt64(demo01AmenityCmd.ExecuteScalar());

                Assert.Multiple(() =>
                {
                    Assert.That(CountTable(conn, "Rooms"), Is.EqualTo(initialRooms));
                    Assert.That(CountTable(conn, "RoomAmenities"), Is.EqualTo(expectedAmenitiesAfterDelete));
                    Assert.That(demo01Amenities, Is.Zero, "Deleted amenities must not be resurrected.");
                    Assert.That(CountTable(conn, "RoomSafetyFeatures"), Is.EqualTo(initialSafety));
                    Assert.That(CountTable(conn, "HouseRuleVersions"), Is.EqualTo(initialRules));
                });
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void AllSeededRoomsSatisfyDomainInvariants()
    {
        var entries = DemoRoomCatalog.CreateAllEntries();
        var ids = entries.Select(e => e.Room.Id).ToList();
        var titles = entries.Select(e => e.Room.Title).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(entries, Has.Count.EqualTo(30));
            Assert.That(ids, Is.Unique);
            Assert.That(titles, Is.Unique);
            Assert.That(entries.All(e => e.Room.Amenities.Count > 0), Is.True);
            Assert.That(entries.All(e => e.Room.SafetyFeatures.Count > 0), Is.True);
            Assert.That(entries.All(e => e.Room.CurrentHouseRules is not null), Is.True);
        });
    }

    [Test]
    public void ProductionDefaultSettings_NoDemoRoomsNoDemoAccounts()
    {
        using var dbContext = new SqliteDbContext(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:"
        });
        using var conn = dbContext.CreateOpenConnection();

        Assert.Multiple(() =>
        {
            Assert.That(CountTable(conn, "Rooms"), Is.Zero);
            Assert.That(CountTable(conn, "Users"), Is.Zero);
            Assert.That(CountTable(conn, "Campuses"), Is.EqualTo(8));
        });
    }

    private static SqliteDbContext CreateExtendedContext() =>
        new(new SqliteSettings
        {
            ConnectionString = "Data Source=:memory:",
            SeedDemoRooms = true,
            SeedExtendedDemoData = true
        });

    private static long CountTable(SqliteConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(1) FROM {tableName};";
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    [TestCase("seed-z115", "Phan Đình Phùng")]
    [TestCase("seed-tan-thinh", "Phan Đình Phùng")]
    [TestCase("seed-thao-nguyen", "Quyết Thắng")]
    [TestCase("seed-thinh-dan", "Quyết Thắng")]
    [TestCase("seed-ktx-32", "Tích Lương")]
    [TestCase("seed-chua-xac-minh", "Quyết Thắng")]
    [TestCase("seed-da-thue", "Quyết Thắng")]
    [TestCase("seed-dong-hy", "Linh Sơn")]
    [TestCase("demo-01", "Quyết Thắng")]
    [TestCase("demo-02", "Phan Đình Phùng")]
    [TestCase("demo-03", "Phan Đình Phùng")]
    [TestCase("demo-04", "Quyết Thắng")]
    [TestCase("demo-05", "Quyết Thắng")]
    [TestCase("demo-06", "Tích Lương")]
    [TestCase("demo-07", "Tích Lương")]
    [TestCase("demo-08", "Tích Lương")]
    [TestCase("demo-09", "Tích Lương")]
    [TestCase("demo-10", "Tích Lương")]
    [TestCase("demo-11", "Tích Lương")]
    [TestCase("demo-12", "Phan Đình Phùng")]
    [TestCase("demo-13", "Phan Đình Phùng")]
    [TestCase("demo-14", "Quan Triều")]
    [TestCase("demo-15", "Phan Đình Phùng")]
    [TestCase("demo-16", "Quan Triều")]
    [TestCase("demo-17", "Phan Đình Phùng")]
    [TestCase("demo-18", "Phan Đình Phùng")]
    [TestCase("demo-19", "Phan Đình Phùng")]
    [TestCase("demo-20", "Phan Đình Phùng")]
    [TestCase("demo-21", "Phan Đình Phùng")]
    [TestCase("demo-22", "Phan Đình Phùng")]
    public void R1_AllSeedRooms_HaveExpectedCurrentWard(string roomId, string expectedWard)
    {
        var room = DemoRoomCatalog.CreateAllEntries().Single(e => e.Room.Id == roomId).Room;

        Assert.That(room.Ward, Is.EqualTo(expectedWard));
    }

    [TestCase("seed-dong-hy", "Tổ 2")]
    [TestCase("demo-02", "Tổ 8 Đường Z115")]
    [TestCase("demo-03", "Tổ 18")]
    [TestCase("demo-04", "Tổ 4 Đường Bắc Sơn")]
    [TestCase("demo-05", "Tổ 32")]
    [TestCase("demo-08", "Ngõ 55 Đường 3/2")]
    [TestCase("demo-09", "Tổ 11")]
    [TestCase("demo-10", "Tổ 2")]
    [TestCase("demo-11", "Tổ 12")]
    [TestCase("demo-12", "Ngõ 14 Đường Mỏ Bạch")]
    [TestCase("demo-13", "Tổ 15 Đường Lương Ngọc Quyến")]
    [TestCase("demo-15", "Tổ 7")]
    [TestCase("demo-16", "Ngõ 19 Đường Mỏ Bạch")]
    [TestCase("demo-17", "Ngõ 63 Đường Bắc Sơn")]
    [TestCase("demo-19", "Tổ 14")]
    [TestCase("demo-20", "Ngõ 78 Đường Bắc Sơn")]
    [TestCase("demo-21", "Ngõ 25 Đường Ga Thái Nguyên")]
    [TestCase("demo-22", "Tổ 3 Đường Phù Liễn")]
    public void R2_UpdatedSeedRooms_HaveExpectedAddressLine(string roomId, string expectedAddressLine)
    {
        var room = DemoRoomCatalog.CreateAllEntries().Single(e => e.Room.Id == roomId).Room;

        Assert.That(room.AddressLine, Is.EqualTo(expectedAddressLine));
    }

    [Test]
    public void R3_SeedKtx32_HasCorrectedCoordinates_AndAllOtherSeedRoomsKeepOriginalCoordinates()
    {
        var byId = DemoRoomCatalog.CreateAllEntries().ToDictionary(e => e.Room.Id, e => e.Room, StringComparer.Ordinal);
        (string Id, double Lat, double Lng)[] expected =
        [
            ("seed-z115", 21.5875, 105.8080),
            ("seed-tan-thinh", 21.5790, 105.8120),
            ("seed-thao-nguyen", 21.5900, 105.8020),
            ("seed-thinh-dan", 21.5710, 105.8190),
            ("seed-ktx-32", 21.560524, 105.828066),
            ("seed-chua-xac-minh", 21.5860, 105.8070),
            ("seed-da-thue", 21.5862, 105.8072),
            ("seed-dong-hy", 21.6200, 105.8500),
            ("demo-01", 21.5871, 105.8026),
            ("demo-02", 21.5821, 105.8116),
            ("demo-03", 21.5906, 105.8096),
            ("demo-04", 21.5791, 105.8031),
            ("demo-05", 21.5926, 105.8006),
            ("demo-06", 21.55054, 105.845),
            ("demo-07", 21.54604, 105.8475),
            ("demo-08", 21.55454, 105.839),
            ("demo-09", 21.54354, 105.8415),
            ("demo-10", 21.55654, 105.8495),
            ("demo-11", 21.54754, 105.8365),
            ("demo-12", 21.60011, 105.81913),
            ("demo-13", 21.59461, 105.82463),
            ("demo-14", 21.60411, 105.82613),
            ("demo-15", 21.59211, 105.81663),
            ("demo-16", 21.60161, 105.81463),
            ("demo-17", 21.59761, 105.82913),
            ("demo-18", 21.59027, 105.82912),
            ("demo-19", 21.58377, 105.83062),
            ("demo-20", 21.59327, 105.82412),
            ("demo-21", 21.58627, 105.82112),
            ("demo-22", 21.59477, 105.83362)
        ];

        Assert.Multiple(() =>
        {
            Assert.That(byId, Has.Count.EqualTo(expected.Length));
            foreach (var (id, lat, lng) in expected)
            {
                Assert.That(byId[id].Latitude, Is.EqualTo(lat).Within(1e-6), id);
                Assert.That(byId[id].Longitude, Is.EqualTo(lng).Within(1e-6), id);
            }
        });
    }
}
