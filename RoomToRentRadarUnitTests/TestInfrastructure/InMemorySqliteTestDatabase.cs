using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Configurations;
using RoomToRentRadar.Datastore.Sqlite.Context;

namespace RoomToRentRadarUnitTests.TestInfrastructure;

/// <summary>
/// Isolated SQLite test database backed by either <c>:memory:</c> or a temporary <c>.db</c> file,
/// with automatic schema migration and deterministic cleanup on disposal.
/// </summary>
public sealed class InMemorySqliteTestDatabase : IDisposable
{
    private static readonly string[] SidecarSuffixes = [string.Empty, "-wal", "-shm", "-journal"];
    private bool _disposed;

    public InMemorySqliteTestDatabase(
        bool useFileDatabase = false,
        bool seedDemoRooms = false,
        bool seedExtendedDemoData = false)
        : this(CreateSettings(useFileDatabase, seedDemoRooms, seedExtendedDemoData, out var databasePath), databasePath)
    {
    }

    public InMemorySqliteTestDatabase(SqliteSettings settings, string? databasePath = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        DatabasePath = databasePath;
        DbContext = new SqliteDbContext(settings);
        DbContext.EnsureSchemaInitialized();
    }

    public SqliteDbContext DbContext { get; }

    public string? DatabasePath { get; }

    public SqliteConnectionLease OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return SqliteConnectionLease.Acquire(DbContext);
    }

    public int ExecuteNonQuery(string sql, params (string Name, object? Value)[] parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        using var lease = OpenConnection();
        using var command = CreateCommand(lease.Connection, sql, parameters);
        return command.ExecuteNonQuery();
    }

    public T? ExecuteScalar<T>(string sql, params (string Name, object? Value)[] parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        using var lease = OpenConnection();
        using var command = CreateCommand(lease.Connection, sql, parameters);
        var result = command.ExecuteScalar();
        if (result is null or DBNull)
        {
            return default;
        }

        var targetType = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        return (T)Convert.ChangeType(result, targetType, CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DbContext.Dispose();
        SqliteConnection.ClearAllPools();

        if (DatabasePath is null)
        {
            return;
        }

        foreach (var suffix in SidecarSuffixes)
        {
            var path = DatabasePath + suffix;
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                // Best-effort cleanup for temporary SQLite sidecar files.
            }
        }
    }

    private static SqliteSettings CreateSettings(
        bool useFileDatabase,
        bool seedDemoRooms,
        bool seedExtendedDemoData,
        out string? databasePath)
    {
        databasePath = useFileDatabase
            ? Path.Combine(Path.GetTempPath(), $"rtrr-test-{Guid.NewGuid():N}.db")
            : null;

        return new SqliteSettings
        {
            ConnectionString = databasePath is null ? "Data Source=:memory:" : $"Data Source={databasePath}",
            SeedDemoRooms = seedDemoRooms,
            SeedExtendedDemoData = seedExtendedDemoData
        };
    }

    private static SqliteCommand CreateCommand(
        SqliteConnection connection,
        string sql,
        (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
