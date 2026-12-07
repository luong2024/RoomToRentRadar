using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Shared SQLite schema/corruption recovery helper for stores sharing <c>roomtorentradar-cache.db3</c>
/// (<c>SqliteCacheStore</c> and <c>SqliteCompareTrayStore</c>). Deletes database files only when
/// SQLite reports corruption or an unreadable header (codes 11 and 26).
/// </summary>
public static class SqliteCorruptionRecovery
{
    public const int SqliteCorruptErrorCode = 11;
    public const int SqliteNotADbErrorCode = 26;

    public static bool IsCorruptDatabaseError(SqliteException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception.SqliteErrorCode is SqliteCorruptErrorCode or SqliteNotADbErrorCode;
    }

    public static string CreateConnectionString(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        return new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
    }

    public static async Task<TResult> ExecuteWithRecoveryAsync<TResult>(
        string databasePath,
        Func<SqliteConnection, CancellationToken, Task> ensureSchemaAsync,
        Func<SqliteConnection, CancellationToken, Task<TResult>> work,
        ILogger? logger,
        string operationName,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(ensureSchemaAsync);
        ArgumentNullException.ThrowIfNull(work);

        var connectionString = CreateConnectionString(databasePath);

        try
        {
            await using var connection = await OpenAsync(databasePath, connectionString, ensureSchemaAsync, cancellationToken);
            return await work(connection, cancellationToken);
        }
        catch (SqliteException ex) when (IsCorruptDatabaseError(ex))
        {
            logger?.LogWarning(ex, "SQLite corruption error {ErrorCode} during {Operation}; recreating database.", ex.SqliteErrorCode, operationName);
            DeleteDatabaseFiles(databasePath, logger);

            await using var recovered = await OpenAsync(databasePath, connectionString, ensureSchemaAsync, cancellationToken);
            return await work(recovered, cancellationToken);
        }
    }

    public static void DeleteDatabaseFiles(string databasePath, ILogger? logger = null)
    {
        try
        {
            SqliteConnection.ClearAllPools();
            DeleteIfExists(databasePath);
            DeleteIfExists(databasePath + "-wal");
            DeleteIfExists(databasePath + "-shm");
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Unable to delete corrupt SQLite database files.");
        }
    }

    private static async Task<SqliteConnection> OpenAsync(
        string databasePath,
        string connectionString,
        Func<SqliteConnection, CancellationToken, Task> ensureSchemaAsync,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connection = new SqliteConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await ensureSchemaAsync(connection, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
