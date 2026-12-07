using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;

namespace RoomToRentRadarUnitTests.TestInfrastructure.Tests;

[TestFixture]
public class InMemorySqliteTestDatabaseTests
{
    [Test]
    public void Constructor_InMemoryDefault_InitializesSchemaAndReferenceCampuses()
    {
        using var db = new InMemorySqliteTestDatabase();

        var campusCount = db.ExecuteScalar<long>("SELECT COUNT(*) FROM Campuses;");

        Assert.Multiple(() =>
        {
            Assert.That(db.DatabasePath, Is.Null);
            Assert.That(campusCount, Is.GreaterThan(0));
        });
    }

    [Test]
    public void OpenConnection_InMemoryMultipleLeases_PreservesDataAcrossDisposals()
    {
        using var db = new InMemorySqliteTestDatabase();

        using (var firstLease = db.OpenConnection())
        {
            using var cmd = firstLease.Connection.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Campuses (Id, Name, ShortName, Latitude, Longitude)
                VALUES ('TEST_CAMPUS', 'Test Campus', 'TC', 21.5851, 105.8066);
                """;
            cmd.ExecuteNonQuery();
        }

        var persisted = db.ExecuteScalar<string>(
            "SELECT Name FROM Campuses WHERE Id = @id;",
            ("@id", "TEST_CAMPUS"));

        Assert.That(persisted, Is.EqualTo("Test Campus"));
    }

    [Test]
    public void SqliteConnectionLease_OwnsConnectionTrue_DisposesUnderlyingConnection()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"rtrr-lease-{Guid.NewGuid():N}.db");
        try
        {
            using var dbContext = new SqliteDbContext(new SqliteSettings
            {
                ConnectionString = $"Data Source={tempPath}"
            });

            var lease = SqliteConnectionLease.Acquire(dbContext);
            var connection = lease.Connection;
            lease.Dispose();

            Assert.That(connection.State, Is.EqualTo(System.Data.ConnectionState.Closed));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    [Test]
    public void Dispose_FileDatabase_RemovesTemporaryDatabaseFile()
    {
        string? dbPath;
        using (var db = new InMemorySqliteTestDatabase(useFileDatabase: true))
        {
            dbPath = db.DatabasePath;
            Assert.That(dbPath, Is.Not.Null.And.Not.Empty);
            Assert.That(File.Exists(dbPath), Is.True);
        }

        Assert.That(File.Exists(dbPath!), Is.False);
    }

    [Test]
    public void OpenConnection_AfterDispose_ThrowsObjectDisposedException()
    {
        var db = new InMemorySqliteTestDatabase();
        db.Dispose();

        Assert.Throws<ObjectDisposedException>(() => db.OpenConnection());
    }
}
