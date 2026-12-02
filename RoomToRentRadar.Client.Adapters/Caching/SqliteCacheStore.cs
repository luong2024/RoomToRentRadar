using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Thread-safe, crash-resilient SQLite offline cache store (ADR-004, erd.md §5).
/// Stores no secrets, expires queries after 24h and room details/campuses after 7 days,
/// and caps stored rows to 5 queries and 50 room details.
/// </summary>
public sealed class SqliteCacheStore : ICacheStore
{
    private const int SchemaVersion = 1;
    private const int MaxCachedQueries = 5;
    private const int MaxCachedRoomDetails = 50;
    private static readonly TimeSpan QueryTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan RoomDetailTtl = TimeSpan.FromDays(7);
    private static readonly TimeSpan CampusTtl = TimeSpan.FromDays(7);

    private readonly string _databasePath;
    private readonly string _connectionString;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqliteCacheStore>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private long _generation;
    private bool _initialized;

    public SqliteCacheStore(
        CacheOptions options,
        TimeProvider? timeProvider = null,
        ILogger<SqliteCacheStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _databasePath = options.DatabasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
    }

    public long Generation => Interlocked.Read(ref _generation);

    public Task<CacheEntry<PagedResult<RoomCardDto>>?> GetQueryAsync(
        string queryKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queryKey);

        return ExecuteReadAsync(
            "GetQuery",
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT Payload, ETag, FetchedAtUtc
                    FROM CachedQueries
                    WHERE QueryKey = $queryKey;
                    """;
                command.Parameters.AddWithValue("$queryKey", queryKey);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return ReadEntry<PagedResult<RoomCardDto>>(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.GetString(2),
                    QueryTtl);
            },
            cancellationToken);
    }

    public Task SetQueryAsync(
        string queryKey,
        PagedResult<RoomCardDto> value,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queryKey);
        ArgumentNullException.ThrowIfNull(value);

        return ExecuteWriteAsync(
            "SetQuery",
            expectedGeneration,
            async (connection, ct) =>
            {
                var payload = JsonSerializer.Serialize(value, ApiResponseReader.JsonOptions);
                var nowText = FormatUtc(_timeProvider.GetUtcNow());

                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                await using (var upsert = connection.CreateCommand())
                {
                    upsert.Transaction = transaction;
                    upsert.CommandText = """
                        INSERT INTO CachedQueries (QueryKey, Payload, ETag, FetchedAtUtc)
                        VALUES ($queryKey, $payload, $eTag, $fetchedAtUtc)
                        ON CONFLICT(QueryKey) DO UPDATE SET
                            Payload = excluded.Payload,
                            ETag = excluded.ETag,
                            FetchedAtUtc = excluded.FetchedAtUtc;
                        """;
                    upsert.Parameters.AddWithValue("$queryKey", queryKey);
                    upsert.Parameters.AddWithValue("$payload", payload);
                    upsert.Parameters.AddWithValue("$eTag", (object?)eTag ?? DBNull.Value);
                    upsert.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                    await upsert.ExecuteNonQueryAsync(ct);
                }

                await using (var prune = connection.CreateCommand())
                {
                    prune.Transaction = transaction;
                    prune.CommandText = """
                        DELETE FROM CachedQueries
                        WHERE rowid NOT IN (
                            SELECT rowid
                            FROM CachedQueries
                            ORDER BY FetchedAtUtc DESC, rowid DESC
                            LIMIT $limit
                        );
                        """;
                    prune.Parameters.AddWithValue("$limit", MaxCachedQueries);
                    await prune.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    public Task<CacheEntry<RoomDetailDto>?> GetRoomDetailAsync(
        string roomId,
        string campusId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedCampusId = NormalizeCampusId(campusId);

        return ExecuteReadAsync(
            "GetRoomDetail",
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT Payload, ETag, FetchedAtUtc
                    FROM CachedRoomDetails
                    WHERE RoomId = $roomId AND CampusId = $campusId;
                    """;
                command.Parameters.AddWithValue("$roomId", roomId);
                command.Parameters.AddWithValue("$campusId", normalizedCampusId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return ReadEntry<RoomDetailDto>(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.GetString(2),
                    RoomDetailTtl);
            },
            cancellationToken);
    }

    public Task SetRoomDetailAsync(
        string roomId,
        string campusId,
        RoomDetailDto value,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentNullException.ThrowIfNull(value);
        var normalizedCampusId = NormalizeCampusId(campusId);

        return ExecuteWriteAsync(
            "SetRoomDetail",
            expectedGeneration,
            async (connection, ct) =>
            {
                var payload = JsonSerializer.Serialize(value, ApiResponseReader.JsonOptions);
                var nowText = FormatUtc(_timeProvider.GetUtcNow());

                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                await using (var upsert = connection.CreateCommand())
                {
                    upsert.Transaction = transaction;
                    upsert.CommandText = """
                        INSERT INTO CachedRoomDetails (RoomId, CampusId, Payload, ETag, FetchedAtUtc)
                        VALUES ($roomId, $campusId, $payload, $eTag, $fetchedAtUtc)
                        ON CONFLICT(RoomId, CampusId) DO UPDATE SET
                            Payload = excluded.Payload,
                            ETag = excluded.ETag,
                            FetchedAtUtc = excluded.FetchedAtUtc;
                        """;
                    upsert.Parameters.AddWithValue("$roomId", roomId);
                    upsert.Parameters.AddWithValue("$campusId", normalizedCampusId);
                    upsert.Parameters.AddWithValue("$payload", payload);
                    upsert.Parameters.AddWithValue("$eTag", (object?)eTag ?? DBNull.Value);
                    upsert.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                    await upsert.ExecuteNonQueryAsync(ct);
                }

                await using (var prune = connection.CreateCommand())
                {
                    prune.Transaction = transaction;
                    prune.CommandText = """
                        DELETE FROM CachedRoomDetails
                        WHERE rowid NOT IN (
                            SELECT rowid
                            FROM CachedRoomDetails
                            ORDER BY FetchedAtUtc DESC, rowid DESC
                            LIMIT $limit
                        );
                        """;
                    prune.Parameters.AddWithValue("$limit", MaxCachedRoomDetails);
                    await prune.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    public Task TouchRoomDetailAsync(
        string roomId,
        string campusId,
        string? eTag,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedCampusId = NormalizeCampusId(campusId);

        return ExecuteWriteAsync(
            "TouchRoomDetail",
            expectedGeneration,
            async (connection, ct) =>
            {
                var nowText = FormatUtc(_timeProvider.GetUtcNow());

                await using var command = connection.CreateCommand();
                command.CommandText = """
                    UPDATE CachedRoomDetails
                    SET ETag = COALESCE($eTag, ETag),
                        FetchedAtUtc = $fetchedAtUtc
                    WHERE RoomId = $roomId AND CampusId = $campusId;
                    """;
                command.Parameters.AddWithValue("$eTag", (object?)eTag ?? DBNull.Value);
                command.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                command.Parameters.AddWithValue("$roomId", roomId);
                command.Parameters.AddWithValue("$campusId", normalizedCampusId);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task RemoveRoomDetailAsync(
        string roomId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        return ExecuteWriteAsync(
            "RemoveRoomDetail",
            expectedGeneration: null,
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    DELETE FROM CachedRoomDetails
                    WHERE RoomId = $roomId;
                    """;
                command.Parameters.AddWithValue("$roomId", roomId);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task<CacheEntry<IReadOnlyList<CampusDto>>?> GetCampusesAsync(
        CancellationToken cancellationToken = default)
    {
        return ExecuteReadAsync(
            "GetCampuses",
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT Payload, FetchedAtUtc
                    FROM CachedCampuses
                    WHERE Id = 1;
                    """;

                await using var reader = await command.ExecuteReaderAsync(ct);
                if (!await reader.ReadAsync(ct))
                {
                    return null;
                }

                return ReadEntry<IReadOnlyList<CampusDto>>(
                    reader.GetString(0),
                    eTag: null,
                    reader.GetString(1),
                    CampusTtl);
            },
            cancellationToken);
    }

    public Task SetCampusesAsync(
        IReadOnlyList<CampusDto> campuses,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(campuses);

        return ExecuteWriteAsync(
            "SetCampuses",
            expectedGeneration,
            async (connection, ct) =>
            {
                var payload = JsonSerializer.Serialize(campuses, ApiResponseReader.JsonOptions);
                var nowText = FormatUtc(_timeProvider.GetUtcNow());

                await using var command = connection.CreateCommand();
                command.CommandText = """
                    INSERT INTO CachedCampuses (Id, Payload, FetchedAtUtc)
                    VALUES (1, $payload, $fetchedAtUtc)
                    ON CONFLICT(Id) DO UPDATE SET
                        Payload = excluded.Payload,
                        FetchedAtUtc = excluded.FetchedAtUtc;
                    """;
                command.Parameters.AddWithValue("$payload", payload);
                command.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task ClearAsync(CancellationToken cancellationToken = default)
    {
        // Increment generation synchronously before awaiting the gate so concurrent writers abort immediately.
        Interlocked.Increment(ref _generation);

        return ExecuteWriteAsync(
            "Clear",
            expectedGeneration: null,
            async (connection, ct) =>
            {
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = """
                    DELETE FROM CachedQueries;
                    DELETE FROM CachedRoomDetails;
                    DELETE FROM CachedCampuses;
                    """;
                await command.ExecuteNonQueryAsync(ct);
                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    private CacheEntry<T>? ReadEntry<T>(string payload, string? eTag, string fetchedAtText, TimeSpan ttl)
    {
        if (!DateTimeOffset.TryParseExact(
                fetchedAtText,
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var fetchedAtUtc))
        {
            return null;
        }

        if (fetchedAtUtc.Add(ttl) <= _timeProvider.GetUtcNow())
        {
            return null;
        }

        var value = JsonSerializer.Deserialize<T>(payload, ApiResponseReader.JsonOptions);
        return value is null ? null : new CacheEntry<T>(value, eTag, fetchedAtUtc);
    }

    private async Task<CacheEntry<T>?> ExecuteReadAsync<T>(
        string operationName,
        Func<SqliteConnection, CancellationToken, Task<CacheEntry<T>?>> work,
        CancellationToken cancellationToken)
    {
        return await Task.Run(async () =>
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                return await ExecuteWithCorruptionRecoveryAsync(operationName, work, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Offline cache {Operation} failed.", operationName);
                return null;
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    private async Task ExecuteWriteAsync(
        string operationName,
        long? expectedGeneration,
        Func<SqliteConnection, CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        if (expectedGeneration.HasValue && Interlocked.Read(ref _generation) != expectedGeneration.Value)
        {
            return;
        }

        await Task.Run(async () =>
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (expectedGeneration.HasValue && Interlocked.Read(ref _generation) != expectedGeneration.Value)
                {
                    return;
                }

                await ExecuteWithCorruptionRecoveryAsync<object?>(
                    operationName,
                    async (connection, ct) =>
                    {
                        await work(connection, ct);
                        return null;
                    },
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Offline cache {Operation} failed.", operationName);
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    private async Task<TResult?> ExecuteWithCorruptionRecoveryAsync<TResult>(
        string operationName,
        Func<SqliteConnection, CancellationToken, Task<TResult?>> work,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await OpenInitializedConnectionAsync(cancellationToken);
            return await work(connection, cancellationToken);
        }
        catch (SqliteException ex)
        {
            _logger?.LogWarning(ex, "Offline cache {Operation} encountered SQLite error; recreating database.", operationName);
            TryDeleteCorruptDatabaseFiles();
            _initialized = false;

            await using var recovered = await OpenInitializedConnectionAsync(cancellationToken);
            return await work(recovered, cancellationToken);
        }
    }

    private async Task<SqliteConnection> OpenInitializedConnectionAsync(CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            if (!_initialized)
            {
                await EnsureSchemaAsync(connection, cancellationToken);
                _initialized = true;
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task EnsureSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(await pragmaCmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        if (version != 0 && version != SchemaVersion)
        {
            throw new SqliteException($"Unexpected offline cache schema version {version}.", 11);
        }

        await using var schemaCmd = connection.CreateCommand();
        schemaCmd.CommandText = """
            CREATE TABLE IF NOT EXISTS CachedQueries (
                QueryKey TEXT PRIMARY KEY,
                Payload TEXT NOT NULL,
                ETag TEXT NULL,
                FetchedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS CachedRoomDetails (
                RoomId TEXT NOT NULL,
                CampusId TEXT NOT NULL,
                Payload TEXT NOT NULL,
                ETag TEXT NULL,
                FetchedAtUtc TEXT NOT NULL,
                PRIMARY KEY (RoomId, CampusId)
            );
            CREATE TABLE IF NOT EXISTS CachedCampuses (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                Payload TEXT NOT NULL,
                FetchedAtUtc TEXT NOT NULL
            );
            PRAGMA user_version = 1;
            """;
        await schemaCmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private void TryDeleteCorruptDatabaseFiles()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            DeleteIfExists(_databasePath);
            DeleteIfExists(_databasePath + "-wal");
            DeleteIfExists(_databasePath + "-shm");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Unable to delete corrupt offline cache files.");
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static string NormalizeCampusId(string? campusId)
        => string.IsNullOrWhiteSpace(campusId) ? string.Empty : campusId;

    private static string FormatUtc(DateTimeOffset timestamp)
        => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
