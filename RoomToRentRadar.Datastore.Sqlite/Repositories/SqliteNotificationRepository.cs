using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>SQLite persistence for in-app notification inbox (<c>docs/erd.md</c> §4.13, anti-IDOR).</summary>
public sealed class SqliteNotificationRepository : INotificationRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteNotificationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task AddAsync(Notification notification, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(notification);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Notifications (Id, UserId, Type, Title, Body, TargetType, TargetId, IsRead, CreatedAtUtc)
            VALUES (@id, @userId, @type, @title, @body, @targetType, @targetId, @isRead, @createdAtUtc);
            """;
        cmd.Parameters.AddWithValue("@id", notification.Id);
        cmd.Parameters.AddWithValue("@userId", notification.UserId);
        cmd.Parameters.AddWithValue("@type", notification.Type.ToString());
        cmd.Parameters.AddWithValue("@title", notification.Title);
        cmd.Parameters.AddWithValue("@body", notification.Body);
        cmd.Parameters.AddWithValue("@targetType", notification.TargetType.HasValue ? notification.TargetType.Value.ToString() : DBNull.Value);
        cmd.Parameters.AddWithValue("@targetId", (object?)notification.TargetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@isRead", notification.IsRead ? 1 : 0);
        cmd.Parameters.AddWithValue("@createdAtUtc", notification.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<PagedNotificationEntries> ListByUserIdAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var offset = (pageNumber - 1) * pageSize;

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        int totalCount;
        int unreadCount;
        await using (var countCmd = lease.CreateCommand())
        {
            countCmd.CommandText = """
                SELECT
                    COUNT(1),
                    COALESCE(SUM(CASE WHEN IsRead = 0 THEN 1 ELSE 0 END), 0)
                FROM Notifications
                WHERE UserId = @userId;
                """;
            countCmd.Parameters.AddWithValue("@userId", userId);

            await using var countReader = await countCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            await countReader.ReadAsync(ct).ConfigureAwait(false);
            totalCount = countReader.GetInt32(0);
            unreadCount = countReader.GetInt32(1);
        }

        var items = new List<Notification>();
        await using (var listCmd = lease.CreateCommand())
        {
            listCmd.CommandText = """
                SELECT Id, UserId, Type, Title, Body, TargetType, TargetId, IsRead, CreatedAtUtc
                FROM Notifications
                WHERE UserId = @userId
                ORDER BY CreatedAtUtc DESC, Id ASC
                LIMIT @limit OFFSET @offset;
                """;
            listCmd.Parameters.AddWithValue("@userId", userId);
            listCmd.Parameters.AddWithValue("@limit", pageSize);
            listCmd.Parameters.AddWithValue("@offset", offset);

            await using var reader = await listCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                items.Add(Map(reader));
            }
        }

        return new PagedNotificationEntries(items, totalCount, unreadCount);
    }

    public async Task MarkReadAsync(
        string userId,
        IReadOnlyCollection<string>? ids,
        bool markAll,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var gate = await SqliteSharedConnectionGate.AcquireAsync(_dbContext, ct: ct).ConfigureAwait(false);
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.Parameters.AddWithValue("@userId", userId);

        if (markAll)
        {
            cmd.CommandText = "UPDATE Notifications SET IsRead = 1 WHERE UserId = @userId AND IsRead = 0;";
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return;
        }

        if (ids is null || ids.Count == 0)
        {
            return;
        }

        var distinct = ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (distinct.Length == 0)
        {
            return;
        }

        var placeholders = new string[distinct.Length];
        for (var i = 0; i < distinct.Length; i++)
        {
            var paramName = $"@id{i}";
            placeholders[i] = paramName;
            cmd.Parameters.AddWithValue(paramName, distinct[i]);
        }

        cmd.CommandText = $"UPDATE Notifications SET IsRead = 1 WHERE UserId = @userId AND IsRead = 0 AND Id IN ({string.Join(", ", placeholders)});";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static Notification Map(SqliteDataReader reader) =>
        Notification.Rehydrate(
            id: reader.GetString(0),
            userId: reader.GetString(1),
            type: Enum.Parse<NotificationType>(reader.GetString(2), ignoreCase: false),
            title: reader.GetString(3),
            body: reader.GetString(4),
            targetType: reader.IsDBNull(5) ? null : Enum.Parse<NotificationTargetType>(reader.GetString(5), ignoreCase: false),
            targetId: reader.IsDBNull(6) ? null : reader.GetString(6),
            isRead: reader.GetInt32(7) != 0,
            createdAtUtc: DateTime.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
}
