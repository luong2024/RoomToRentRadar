using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Client.Adapters.Caching;
using RoomToRentRadar.Services.Compare.Core;
using SQLitePCL;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// On-device SQLite persistence for <c>CompareTray</c> inside <c>roomtorentradar-cache.db3</c>
/// (BR-CPR-01, docs/erd.md §5). Shares corruption recovery with <see cref="SqliteCacheStore"/>
/// and never throws SQLite failures to callers.
/// </summary>
public sealed class SqliteCompareTrayStore : ICompareTrayStore
{
    private readonly string _databasePath;
    private readonly ILogger<SqliteCompareTrayStore>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    static SqliteCompareTrayStore()
    {
        Batteries_V2.Init();
    }

    public SqliteCompareTrayStore(string databasePath, ILogger<SqliteCompareTrayStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _databasePath = databasePath;
        _logger = logger;
    }

    public async Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await SqliteCorruptionRecovery.ExecuteWithRecoveryAsync<IReadOnlyList<CompareTrayItem>>(
                _databasePath,
                EnsureSchemaAsync,
                async (conn, token) =>
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = """
                        SELECT RoomId, Title, AddedAtUtc
                        FROM CompareTray
                        ORDER BY AddedAtUtc ASC, RoomId ASC
                        LIMIT 3;
                        """;

                    var items = new List<CompareTrayItem>(ICompareTrayService.MaxItems);
                    await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
                    while (await reader.ReadAsync(token).ConfigureAwait(false))
                    {
                        var roomId = reader.GetString(0);
                        var title = reader.GetString(1);
                        var addedText = reader.GetString(2);
                        var addedUtc = DateTime.TryParse(
                            addedText,
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind,
                            out var parsed)
                            ? parsed.ToUniversalTime()
                            : DateTime.UtcNow;

                        items.Add(new CompareTrayItem(roomId, title, addedUtc));
                    }

                    return items;
                },
                _logger,
                "CompareTray.Load",
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Compare tray load failed.");
            return Array.Empty<CompareTrayItem>();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await SqliteCorruptionRecovery.ExecuteWithRecoveryAsync<object?>(
                _databasePath,
                EnsureSchemaAsync,
                async (conn, token) =>
                {
                    await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);

                    await using (var deleteCmd = conn.CreateCommand())
                    {
                        deleteCmd.Transaction = tx;
                        deleteCmd.CommandText = "DELETE FROM CompareTray;";
                        await deleteCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    await using (var insertCmd = conn.CreateCommand())
                    {
                        insertCmd.Transaction = tx;
                        insertCmd.CommandText = """
                            INSERT INTO CompareTray (RoomId, Title, AddedAtUtc)
                            VALUES (@roomId, @title, @addedAtUtc);
                            """;
                        var roomIdParam = insertCmd.Parameters.Add("@roomId", SqliteType.Text);
                        var titleParam = insertCmd.Parameters.Add("@title", SqliteType.Text);
                        var addedParam = insertCmd.Parameters.Add("@addedAtUtc", SqliteType.Text);

                        foreach (var item in items.Take(ICompareTrayService.MaxItems))
                        {
                            roomIdParam.Value = item.RoomId;
                            titleParam.Value = item.Title;
                            addedParam.Value = item.AddedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                            await insertCmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                        }
                    }

                    await tx.CommitAsync(token).ConfigureAwait(false);
                    return null;
                },
                _logger,
                "CompareTray.Save",
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Compare tray save failed.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task EnsureSchemaAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS CompareTray (
                RoomId     TEXT PRIMARY KEY,
                Title      TEXT NOT NULL,
                AddedAtUtc TEXT NOT NULL
            );
            """;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
