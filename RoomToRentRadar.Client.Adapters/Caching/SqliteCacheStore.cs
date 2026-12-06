using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Client.Adapters.Http;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Campuses;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;

namespace RoomToRentRadar.Client.Adapters.Caching;

/// <summary>
/// Thread-safe, crash-resilient SQLite offline cache store (ADR-004, erd.md §5).
/// Stores no secrets, expires queries/favourites after 24h and room details/campuses after 7 days,
/// caps stored rows to 5 queries and 50 room details, and persists queued offline operations.
/// </summary>
public sealed class SqliteCacheStore : ICacheStore
{
    private const int SchemaVersion = 1;
    private const int MaxCachedQueries = 5;
    private const int MaxCachedRoomDetails = 50;
    private static readonly TimeSpan QueryTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan FavouritesTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan RoomDetailTtl = TimeSpan.FromDays(7);
    private static readonly TimeSpan CampusTtl = TimeSpan.FromDays(7);

    private readonly string _databasePath;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SqliteCacheStore>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private long _generation;

    public SqliteCacheStore(
        CacheOptions options,
        TimeProvider? timeProvider = null,
        ILogger<SqliteCacheStore>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _databasePath = options.DatabasePath;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger;
    }

    public long Generation => Interlocked.Read(ref _generation);

    public event EventHandler? Cleared;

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

    public Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> GetFavouritesAsync(
        string campusId,
        CancellationToken cancellationToken = default)
    {
        var normalizedCampusId = NormalizeCampusId(campusId);

        return ExecuteReadAsync(
            "GetFavourites",
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT Payload, FetchedAtUtc
                    FROM CachedFavourites
                    WHERE CampusId = $campusId
                    ORDER BY rowid ASC;
                    """;
                command.Parameters.AddWithValue("$campusId", normalizedCampusId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                var items = new List<FavouriteDto>();
                DateTimeOffset? batchFetchedAtUtc = null;
                var nowUtc = _timeProvider.GetUtcNow();

                while (await reader.ReadAsync(ct))
                {
                    if (!TryParseFreshTimestamp(reader.GetString(1), FavouritesTtl, nowUtc, out var fetchedAtUtc))
                    {
                        return null;
                    }

                    var dto = JsonSerializer.Deserialize<FavouriteDto>(reader.GetString(0), ApiResponseReader.JsonOptions);
                    if (dto is null)
                    {
                        return null;
                    }

                    batchFetchedAtUtc ??= fetchedAtUtc;
                    items.Add(dto);
                }

                return await ReadFavouritesOrEmptyMarkerAsync(connection, normalizedCampusId, items, batchFetchedAtUtc, nowUtc, ct);
            },
            cancellationToken);
    }

    private static async Task<CacheEntry<IReadOnlyList<FavouriteDto>>?> ReadFavouritesOrEmptyMarkerAsync(
        SqliteConnection connection,
        string normalizedCampusId,
        List<FavouriteDto> items,
        DateTimeOffset? batchFetchedAtUtc,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        if (items.Count > 0 && batchFetchedAtUtc is not null)
        {
            return new CacheEntry<IReadOnlyList<FavouriteDto>>(items, null, batchFetchedAtUtc.Value);
        }

        await using var metaCmd = connection.CreateCommand();
        metaCmd.CommandText = """
            SELECT FetchedAtUtc
            FROM CachedFavouritesMeta
            WHERE CampusId = $campusId
            LIMIT 1;
            """;
        metaCmd.Parameters.AddWithValue("$campusId", normalizedCampusId);

        var fetchedAtRaw = await metaCmd.ExecuteScalarAsync(ct) as string;
        if (string.IsNullOrWhiteSpace(fetchedAtRaw)
            || !TryParseFreshTimestamp(fetchedAtRaw, FavouritesTtl, nowUtc, out var metaFetchedAtUtc))
        {
            return null;
        }

        return new CacheEntry<IReadOnlyList<FavouriteDto>>([], null, metaFetchedAtUtc);
    }

    public Task SetFavouritesAsync(
        string campusId,
        IReadOnlyList<FavouriteDto> favourites,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(favourites);
        var normalizedCampusId = NormalizeCampusId(campusId);

        return ExecuteWriteAsync(
            "SetFavourites",
            expectedGeneration,
            async (connection, ct) =>
            {
                var nowText = FormatUtc(_timeProvider.GetUtcNow());

                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);
                await using (var clear = connection.CreateCommand())
                {
                    clear.Transaction = transaction;
                    clear.CommandText = "DELETE FROM CachedFavourites WHERE CampusId = $campusId;";
                    clear.Parameters.AddWithValue("$campusId", normalizedCampusId);
                    await clear.ExecuteNonQueryAsync(ct);
                }

                await using (var metaUpsert = connection.CreateCommand())
                {
                    metaUpsert.Transaction = transaction;
                    metaUpsert.CommandText = """
                        INSERT INTO CachedFavouritesMeta (CampusId, FetchedAtUtc)
                        VALUES ($campusId, $fetchedAtUtc)
                        ON CONFLICT(CampusId) DO UPDATE SET
                            FetchedAtUtc = excluded.FetchedAtUtc;
                        """;
                    metaUpsert.Parameters.AddWithValue("$campusId", normalizedCampusId);
                    metaUpsert.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                    await metaUpsert.ExecuteNonQueryAsync(ct);
                }

                foreach (var dto in favourites)
                {
                    if (dto?.Room is null || string.IsNullOrWhiteSpace(dto.Room.Id))
                    {
                        continue;
                    }

                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        INSERT INTO CachedFavourites (RoomId, CampusId, Payload, SavedAtUtc, FetchedAtUtc)
                        VALUES ($roomId, $campusId, $payload, $savedAtUtc, $fetchedAtUtc)
                        ON CONFLICT(RoomId, CampusId) DO UPDATE SET
                            Payload = excluded.Payload,
                            SavedAtUtc = excluded.SavedAtUtc,
                            FetchedAtUtc = excluded.FetchedAtUtc;
                        """;
                    insert.Parameters.AddWithValue("$roomId", dto.Room.Id);
                    insert.Parameters.AddWithValue("$campusId", normalizedCampusId);
                    insert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(dto, ApiResponseReader.JsonOptions));
                    insert.Parameters.AddWithValue("$savedAtUtc", FormatUtc(new DateTimeOffset(DateTime.SpecifyKind(dto.SavedAtUtc, DateTimeKind.Utc))));
                    insert.Parameters.AddWithValue("$fetchedAtUtc", nowText);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    public Task RemoveFavouriteAsync(
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();

        return ExecuteWriteAsync(
            "RemoveFavourite",
            expectedGeneration,
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM CachedFavourites WHERE RoomId = $roomId;";
                command.Parameters.AddWithValue("$roomId", normalizedRoomId);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task<bool> EnqueuePendingOperationAsync(
        PendingOperationKind kind,
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        var normalizedRoomId = roomId.Trim();

        return ExecuteWriteResultAsync(
            "EnqueuePendingOperation",
            expectedGeneration,
            async (connection, ct) =>
            {
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(ct);

                await using (var delete = connection.CreateCommand())
                {
                    delete.Transaction = transaction;
                    delete.CommandText = "DELETE FROM PendingOperations WHERE RoomId = $roomId;";
                    delete.Parameters.AddWithValue("$roomId", normalizedRoomId);
                    await delete.ExecuteNonQueryAsync(ct);
                }

                // Latest offline operation replaces any prior queued operation for this room (no cancel-out).
                var nowText = FormatUtc(_timeProvider.GetUtcNow());
                var operationId = Guid.NewGuid().ToString("N");
                var idempotencyKey = Guid.NewGuid().ToString("N");

                await using (var insert = connection.CreateCommand())
                {
                    insert.Transaction = transaction;
                    insert.CommandText = """
                        INSERT INTO PendingOperations (Id, Kind, RoomId, IdempotencyKey, CreatedAtUtc, Attempts)
                        VALUES ($id, $kind, $roomId, $idempotencyKey, $createdAtUtc, 0);
                        """;
                    insert.Parameters.AddWithValue("$id", operationId);
                    insert.Parameters.AddWithValue("$kind", kind.ToString());
                    insert.Parameters.AddWithValue("$roomId", normalizedRoomId);
                    insert.Parameters.AddWithValue("$idempotencyKey", idempotencyKey);
                    insert.Parameters.AddWithValue("$createdAtUtc", nowText);
                    await insert.ExecuteNonQueryAsync(ct);
                }

                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<PendingOperation>> GetPendingOperationsAsync(
        CancellationToken cancellationToken = default)
    {
        return ExecuteReadValueAsync<IReadOnlyList<PendingOperation>>(
            "GetPendingOperations",
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    SELECT Id, Kind, RoomId, IdempotencyKey, CreatedAtUtc, Attempts
                    FROM PendingOperations
                    ORDER BY CreatedAtUtc ASC, rowid ASC;
                    """;

                await using var reader = await command.ExecuteReaderAsync(ct);
                var operations = new List<PendingOperation>();
                while (await reader.ReadAsync(ct))
                {
                    if (!Enum.TryParse<PendingOperationKind>(reader.GetString(1), ignoreCase: false, out var kind)
                        || !DateTimeOffset.TryParseExact(
                            reader.GetString(4),
                            "O",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                            out var createdAtUtc))
                    {
                        continue;
                    }

                    operations.Add(new PendingOperation(
                        reader.GetString(0),
                        kind,
                        reader.GetString(2),
                        reader.GetString(3),
                        createdAtUtc,
                        reader.GetInt32(5)));
                }

                return operations;
            },
            Array.Empty<PendingOperation>(),
            cancellationToken);
    }

    public Task RemovePendingOperationAsync(
        string operationId,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

        return ExecuteWriteAsync(
            "RemovePendingOperation",
            expectedGeneration,
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM PendingOperations WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", operationId);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task RemovePendingOperationForRoomAsync(
        string roomId,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        return ExecuteWriteAsync(
            "RemovePendingOperationForRoom",
            expectedGeneration,
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM PendingOperations WHERE RoomId = $roomId;";
                command.Parameters.AddWithValue("$roomId", roomId.Trim());
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public Task IncrementPendingOperationAttemptAsync(
        string operationId,
        long expectedGeneration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationId);

        return ExecuteWriteAsync(
            "IncrementPendingOperationAttempt",
            expectedGeneration,
            async (connection, ct) =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE PendingOperations SET Attempts = Attempts + 1 WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", operationId);
                await command.ExecuteNonQueryAsync(ct);
            },
            cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        // Increment generation synchronously before awaiting the gate so concurrent writers abort immediately.
        Interlocked.Increment(ref _generation);
        Cleared?.Invoke(this, EventArgs.Empty);

        await ExecuteWriteAsync(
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
                    DELETE FROM CachedFavourites;
                    DELETE FROM CachedFavouritesMeta;
                    DELETE FROM PendingOperations;
                    """;
                await command.ExecuteNonQueryAsync(ct);
                await transaction.CommitAsync(ct);
            },
            cancellationToken);
    }

    private CacheEntry<T>? ReadEntry<T>(string payload, string? eTag, string fetchedAtText, TimeSpan ttl)
    {
        if (!TryParseFreshTimestamp(fetchedAtText, ttl, _timeProvider.GetUtcNow(), out var fetchedAtUtc))
        {
            return null;
        }

        var value = JsonSerializer.Deserialize<T>(payload, ApiResponseReader.JsonOptions);
        return value is null ? null : new CacheEntry<T>(value, eTag, fetchedAtUtc);
    }

    private static bool TryParseFreshTimestamp(
        string fetchedAtText,
        TimeSpan ttl,
        DateTimeOffset nowUtc,
        out DateTimeOffset fetchedAtUtc)
    {
        if (!DateTimeOffset.TryParseExact(
                fetchedAtText,
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out fetchedAtUtc))
        {
            return false;
        }

        return fetchedAtUtc.Add(ttl) > nowUtc;
    }

    private Task<CacheEntry<T>?> ExecuteReadAsync<T>(
        string operationName,
        Func<SqliteConnection, CancellationToken, Task<CacheEntry<T>?>> work,
        CancellationToken cancellationToken)
        => ExecuteReadValueAsync(operationName, work, fallback: null, cancellationToken);

    private async Task<TResult> ExecuteReadValueAsync<TResult>(
        string operationName,
        Func<SqliteConnection, CancellationToken, Task<TResult>> work,
        TResult fallback,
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
                return fallback;
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    private Task ExecuteWriteAsync(
        string operationName,
        long? expectedGeneration,
        Func<SqliteConnection, CancellationToken, Task> work,
        CancellationToken cancellationToken)
        => ExecuteWriteResultAsync(operationName, expectedGeneration, work, cancellationToken);

    private async Task<bool> ExecuteWriteResultAsync(
        string operationName,
        long? expectedGeneration,
        Func<SqliteConnection, CancellationToken, Task> work,
        CancellationToken cancellationToken)
    {
        if (expectedGeneration.HasValue && Interlocked.Read(ref _generation) != expectedGeneration.Value)
        {
            return false;
        }

        return await Task.Run(async () =>
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                if (expectedGeneration.HasValue && Interlocked.Read(ref _generation) != expectedGeneration.Value)
                {
                    return false;
                }

                await ExecuteWithCorruptionRecoveryAsync<object?>(
                    operationName,
                    async (connection, ct) =>
                    {
                        await work(connection, ct);
                        return null;
                    },
                    cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Offline cache {Operation} failed.", operationName);
                return false;
            }
            finally
            {
                _gate.Release();
            }
        }, cancellationToken);
    }

    private Task<TResult> ExecuteWithCorruptionRecoveryAsync<TResult>(
        string operationName,
        Func<SqliteConnection, CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken)
        => SqliteCorruptionRecovery.ExecuteWithRecoveryAsync(
            _databasePath,
            EnsureSchemaAsync,
            work,
            _logger,
            operationName,
            cancellationToken);

    private static async Task EnsureSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var pragmaCmd = connection.CreateCommand();
        pragmaCmd.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(await pragmaCmd.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        if (version != 0 && version != SchemaVersion)
        {
            throw new SqliteException($"Unexpected offline cache schema version {version}.", SqliteCorruptionRecovery.SqliteCorruptErrorCode);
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
            CREATE TABLE IF NOT EXISTS CachedFavourites (
                RoomId TEXT NOT NULL,
                CampusId TEXT NOT NULL,
                Payload TEXT NOT NULL,
                SavedAtUtc TEXT NOT NULL,
                FetchedAtUtc TEXT NOT NULL,
                PRIMARY KEY (RoomId, CampusId)
            );
            CREATE TABLE IF NOT EXISTS CachedFavouritesMeta (
                CampusId TEXT PRIMARY KEY,
                FetchedAtUtc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS PendingOperations (
                Id TEXT PRIMARY KEY,
                Kind TEXT NOT NULL CHECK (Kind IN ('AddFavourite', 'RemoveFavourite')),
                RoomId TEXT NOT NULL UNIQUE,
                IdempotencyKey TEXT NOT NULL,
                CreatedAtUtc TEXT NOT NULL,
                Attempts INTEGER NOT NULL DEFAULT 0
            );
            """;
        await schemaCmd.ExecuteNonQueryAsync(cancellationToken);

        // Write user_version only on initial schema creation so reads succeed even on read-only/full disks.
        if (version == 0)
        {
            await using var setVersionCmd = connection.CreateCommand();
            setVersionCmd.CommandText = "PRAGMA user_version = 1;";
            await setVersionCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static string NormalizeCampusId(string? campusId)
        => string.IsNullOrWhiteSpace(campusId) ? string.Empty : campusId;

    private static string FormatUtc(DateTimeOffset timestamp)
        => timestamp.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
}
