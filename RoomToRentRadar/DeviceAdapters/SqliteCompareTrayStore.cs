using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Services.Compare.Core;
using SQLitePCL;

namespace RoomToRentRadar.DeviceAdapters;

/// <summary>
/// On-device SQLite persistence for <c>CompareTray</c> inside <c>roomtorentradar-cache.db3</c>
/// (BR-CPR-01, docs/erd.md §5). Contains no secrets.
/// </summary>
public sealed class SqliteCompareTrayStore : ICompareTrayStore
{
    private const string CacheDbFileName = "roomtorentradar-cache.db3";

    private readonly string _connectionString;
    private readonly SemaphoreSlim _initGate = new(1, 1);
    private bool _schemaReady;

    static SqliteCompareTrayStore()
    {
        Batteries_V2.Init();
    }

    public SqliteCompareTrayStore()
        : this(Path.Combine(FileSystem.AppDataDirectory, CacheDbFileName))
    {
    }

    public SqliteCompareTrayStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var directory = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public async Task<IReadOnlyList<CompareTrayItem>> LoadAsync(CancellationToken ct = default)
    {
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT RoomId, Title, AddedAtUtc
            FROM CompareTray
            ORDER BY AddedAtUtc ASC, RoomId ASC
            LIMIT 3;
            """;

        var items = new List<CompareTrayItem>(ICompareTrayService.MaxItems);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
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
    }

    public async Task SaveAsync(IReadOnlyList<CompareTrayItem> items, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        await EnsureSchemaAsync(ct).ConfigureAwait(false);

        await using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        await using (var deleteCmd = conn.CreateCommand())
        {
            deleteCmd.Transaction = tx;
            deleteCmd.CommandText = "DELETE FROM CompareTray;";
            await deleteCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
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
                await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (_schemaReady)
        {
            return;
        }

        await _initGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_schemaReady)
            {
                return;
            }

            await using var conn = new SqliteConnection(_connectionString);
            await conn.OpenAsync(ct).ConfigureAwait(false);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS CompareTray (
                    RoomId     TEXT PRIMARY KEY,
                    Title      TEXT NOT NULL,
                    AddedAtUtc TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            _schemaReady = true;
        }
        finally
        {
            _initGate.Release();
        }
    }
}
