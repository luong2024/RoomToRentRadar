using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Datastore.Sqlite.Seed;
using RoomToRentRadarUnitTests.TestInfrastructure;

namespace RoomToRentRadarUnitTests.Infrastructure;

/// <summary>
/// T08.8 / Migration 0017: address catalog schema, official seed data, and the BR-ADDR-04 legacy
/// room backfill (<c>docs/erd.md</c> §4.1b/§4.4).
/// </summary>
[TestFixture]
public class AddressCatalogSeedAndMigrationTests
{
    private static readonly string[] AddressTableNames = ["AddressHamlets", "AddressProvinces", "AddressWards"];

    private static readonly string[] AddressIndexNames =
    [
        "IX_AddressHamlets_WardId_Active_Sort",
        "IX_AddressProvinces_Active_Sort",
        "IX_AddressWards_ProvinceId_Active_Sort",
        "IX_Rooms_ProvinceId_WardId"
    ];

    [OneTimeSetUp]
    public void InitializeSqliteProvider() => SQLitePCL.Batteries_V2.Init();

    [Test]
    public void Migrate_0017_CreatesCatalogTablesIndexesAndRoomColumns()
    {
        using var connection = OpenMemoryConnection();
        var applied = SqliteMigrator.Migrate(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Does.Contain(17));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(17));

            var tables = ReadNames(connection, "table");
            Assert.That(tables, Is.SupersetOf(AddressTableNames));

            var indexes = ReadNames(connection, "index");
            Assert.That(indexes, Is.SupersetOf(AddressIndexNames));

            var roomColumns = ReadColumns(connection, "Rooms");
            Assert.That(roomColumns, Is.SupersetOf(new[] { "ProvinceId", "WardId", "HamletId", "StreetName" }));

            Assert.That(ReadForeignKeyViolations(connection), Is.Empty);
        });
    }

    [Test]
    public void FreshDatabase_SeedsOfficialCatalog()
    {
        using var db = new InMemorySqliteTestDatabase();
        using var lease = db.OpenConnection();
        var connection = lease.Connection;

        Assert.Multiple(() =>
        {
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressProvinces;"), Is.EqualTo(34));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressProvinces WHERE IsListingSupported = 1;"),
                Is.EqualTo(1));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressProvinces WHERE Id = '19' AND IsListingSupported = 1;"),
                Is.EqualTo(1));

            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressWards WHERE ProvinceId = '19';"),
                Is.EqualTo(92));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressWards WHERE ProvinceId = '19' AND UnitType = 'Ward';"),
                Is.EqualTo(15));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressWards WHERE ProvinceId = '19' AND UnitType = 'Commune';"),
                Is.EqualTo(77));

            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressHamlets;"), Is.EqualTo(13));

            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) - COUNT(DISTINCT Id) FROM AddressProvinces;"), Is.Zero);
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) - COUNT(DISTINCT Id) FROM AddressWards;"), Is.Zero);
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) - COUNT(DISTINCT Id) FROM AddressHamlets;"), Is.Zero);

            Assert.That(ReadForeignKeyViolations(connection), Is.Empty);
        });
    }

    [Test]
    public void Seed_CalledTwice_IsIdempotent()
    {
        using var db = new InMemorySqliteTestDatabase();
        using var lease = db.OpenConnection();
        var connection = lease.Connection;

        var provincesBefore = ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressProvinces;");
        var wardsBefore = ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressWards;");
        var hamletsBefore = ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressHamlets;");

        AddressCatalogSeeder.Seed(connection);
        AddressCatalogSeeder.Seed(connection);

        Assert.Multiple(() =>
        {
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressProvinces;"), Is.EqualTo(provincesBefore));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressWards;"), Is.EqualTo(wardsBefore));
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM AddressHamlets;"), Is.EqualTo(hamletsBefore));
        });
    }

    [Test]
    public void Backfill_MapsLegacyDemoRooms_AndLeavesUnresolvedRoomNull()
    {
        using var db = new InMemorySqliteTestDatabase(seedDemoRooms: true, seedExtendedDemoData: true);
        using var lease = db.OpenConnection();
        var connection = lease.Connection;

        Assert.Multiple(() =>
        {
            Assert.That(ReadScalarLong(connection, "SELECT COUNT(1) FROM Rooms;"), Is.EqualTo(30));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM Rooms WHERE ProvinceId = '19' AND WardId IS NOT NULL;"),
                Is.EqualTo(29));
            Assert.That(
                ReadScalarLong(connection, "SELECT COUNT(1) FROM Rooms WHERE Id = 'seed-dong-hy' AND ProvinceId IS NULL AND WardId IS NULL;"),
                Is.EqualTo(1),
                "Huyện Đồng Hỷ / Chợ Mới is intentionally unresolved (BR-ADDR-04).");
        });

        AssertLegacyWardMapped(connection, "Tân Thịnh", "05443");
        AssertLegacyWardMapped(connection, "Quyết Thắng", "05455");
        AssertLegacyWardMapped(connection, "Trung Thành", "05500");
        AssertLegacyWardMapped(connection, "Tích Lương", "05500");
        AssertLegacyWardMapped(connection, "Phan Đình Phùng", "05443");
        AssertLegacyWardMapped(connection, "Quang Trung", "05443");
        AssertLegacyWardMapped(connection, "Hoàng Văn Thụ", "05443");
        AssertLegacyWardMapped(connection, "Trưng Vương", "05443");

        Assert.Multiple(() =>
        {
            Assert.That(
                ReadScalarText(connection, "SELECT Ward || '|' || District FROM Rooms WHERE Id = 'seed-z115';"),
                Is.EqualTo("Tân Thịnh|TP. Thái Nguyên"),
                "Legacy Ward/District text must never be overwritten.");
            Assert.That(
                ReadScalarText(connection, "SELECT Ward || '|' || District FROM Rooms WHERE Id = 'seed-dong-hy';"),
                Is.EqualTo("Chợ Mới|Huyện Đồng Hỷ"));
        });

        Assert.That(AddressCatalogSeeder.BackfillLegacyRoomAddresses(connection), Is.Zero,
            "Second backfill must be a no-op.");
    }

    [Test]
    public void UpgradePath_FromLegacyRoom_MigratesAndBackfillsWithoutTouchingLegacyText()
    {
        using var connection = OpenMemoryConnection();
        var upTo14 = SqliteMigrator.LoadEmbedded().Where(script => script.Version <= 14).ToList();
        SqliteMigrator.Migrate(connection, upTo14);

        InsertIctuCampus(connection);
        InsertLegacyLandlord(connection, "legacy-landlord");
        InsertLegacyRoom(connection, "legacy-room", "legacy-landlord", "TP. Thái Nguyên", "Quyết Thắng");

        var applied = SqliteMigrator.Migrate(connection);
        AddressCatalogSeeder.Seed(connection);
        var mapped = AddressCatalogSeeder.BackfillLegacyRoomAddresses(connection);

        Assert.Multiple(() =>
        {
            Assert.That(applied, Does.Contain(17));
            Assert.That(ReadUserVersion(connection), Is.EqualTo(17));
            Assert.That(mapped, Is.EqualTo(1));
            Assert.That(
                ReadScalarText(connection, "SELECT ProvinceId || '|' || WardId FROM Rooms WHERE Id = 'legacy-room';"),
                Is.EqualTo("19|05455"));
            Assert.That(
                ReadScalarText(connection, "SELECT Ward || '|' || District FROM Rooms WHERE Id = 'legacy-room';"),
                Is.EqualTo("Quyết Thắng|TP. Thái Nguyên"));
            Assert.That(ReadForeignKeyViolations(connection), Is.Empty);
        });
    }

    [Test]
    public void LegacyMap_LeavesSplitOrAmbiguousWardsUnresolved()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                AddressCatalogSeedData.TryResolveLegacyWard("TP. Thái Nguyên", "Gia Sàng", out _, out _),
                Is.False,
                "Gia Sàng was split across several new wards, so it has no 1-1 mapping (BR-ADDR-04).");
            Assert.That(
                AddressCatalogSeedData.TryResolveLegacyWard("TP. Thái Nguyên", "Cam Giá", out _, out _),
                Is.False,
                "Cam Giá was split across several new wards, so it has no 1-1 mapping (BR-ADDR-04).");
            Assert.That(
                AddressCatalogSeedData.TryResolveLegacyWard("Huyện Đồng Hỷ", "Chợ Mới", out _, out _),
                Is.False,
                "Huyện Đồng Hỷ / Chợ Mới is intentionally unresolved (BR-ADDR-04).");
        });

        Assert.Multiple(() =>
        {
            var resolvedTanThinh = AddressCatalogSeedData.TryResolveLegacyWard(
                "TP. Thái Nguyên", "Tân Thịnh", out var tanThinhProvinceId, out var tanThinhWardId);
            Assert.That(resolvedTanThinh, Is.True);
            Assert.That(tanThinhProvinceId, Is.EqualTo("19"));
            Assert.That(tanThinhWardId, Is.EqualTo("05443"));

            var resolvedTrungThanh = AddressCatalogSeedData.TryResolveLegacyWard(
                "TP. Thái Nguyên", "Trung Thành", out var trungThanhProvinceId, out var trungThanhWardId);
            Assert.That(resolvedTrungThanh, Is.True);
            Assert.That(trungThanhProvinceId, Is.EqualTo("19"));
            Assert.That(trungThanhWardId, Is.EqualTo("05500"));
        });
    }

    private static SqliteConnection OpenMemoryConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        return connection;
    }

    private static void AssertLegacyWardMapped(SqliteConnection connection, string ward, string expectedWardId)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(1) - COUNT(CASE WHEN ProvinceId = '19' AND WardId = @wardId THEN 1 END)
            FROM Rooms
            WHERE Ward = @ward AND District = 'TP. Thái Nguyên';
            """;
        command.Parameters.AddWithValue("@ward", ward);
        command.Parameters.AddWithValue("@wardId", expectedWardId);
        var unmapped = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(
                ReadScalarLong(connection,
                    "SELECT COUNT(1) FROM Rooms WHERE Ward = @ward AND District = 'TP. Thái Nguyên';",
                    ("@ward", ward)),
                Is.GreaterThan(0),
                $"Expected at least one demo room in ward '{ward}'.");
            Assert.That(unmapped, Is.Zero, $"Ward '{ward}' must map to '{expectedWardId}'.");
        });
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void InsertIctuCampus(SqliteConnection connection) =>
        Execute(connection, """
            INSERT OR IGNORE INTO Campuses (Id, Name, ShortName, Latitude, Longitude, IsDefault, SortOrder)
            VALUES ('ICTU', 'Trường Đại học Công nghệ Thông tin và Truyền thông', 'ICTU', 21.5851, 105.8066, 1, 1);
            """);

    private static void InsertLegacyLandlord(SqliteConnection connection, string id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Users (
                Id, Email, NormalizedEmail, FullName, Role, AuthProvider, IsVerified, FailedLoginCount,
                SelectedCampusId, PreferredLanguage, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, 'legacy@example.com', 'LEGACY@EXAMPLE.COM', 'Legacy Landlord', 'Landlord', 'Local', 1, 0,
                'ICTU', 'vi', '2026-11-18T00:00:00.0000000Z', '2026-11-18T00:00:00.0000000Z', 1
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.ExecuteNonQuery();
    }

    private static void InsertLegacyRoom(
        SqliteConnection connection,
        string id,
        string landlordId,
        string district,
        string ward)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Rooms (
                Id, LandlordId, Title, Description, RoomType, MonthlyRentVnd, DepositVnd, AreaM2,
                AddressLine, Ward, District, Latitude, Longitude, Status, NeedsReReview, IsSafetyVerified,
                LastUpdatedAtUtc, CreatedAtUtc, Version
            ) VALUES (
                @id, @landlordId, 'Phòng trọ cũ gần ICTU', 'Mô tả phòng', 'BoardingRoom', 1500000, 1500000, 20.0,
                'Đường Z115', @ward, @district, 21.5851, 105.8066, 'Available', 0, 0,
                '2026-11-18T00:00:00.0000000Z', '2026-11-18T00:00:00.0000000Z', 1
            );
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@landlordId", landlordId);
        command.Parameters.AddWithValue("@ward", ward);
        command.Parameters.AddWithValue("@district", district);
        command.ExecuteNonQuery();
    }

    private static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static long ReadScalarLong(
        SqliteConnection connection,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string ReadScalarText(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (string)command.ExecuteScalar()!;
    }

    private static List<string> ReadNames(SqliteConnection connection, string type)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = @type AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        command.Parameters.AddWithValue("@type", type);

        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }

    private static List<string> ReadColumns(SqliteConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info('{tableName}');";

        var columns = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }

        return columns;
    }

    private static List<string> ReadForeignKeyViolations(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_key_check;";

        var violations = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            violations.Add($"{reader.GetString(0)} rowid={reader.GetInt64(1)} references {reader.GetString(2)}");
        }

        return violations;
    }
}
