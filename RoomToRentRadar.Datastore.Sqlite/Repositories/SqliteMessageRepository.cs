using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence for append-only <c>Messages</c>
/// (<c>docs/erd.md</c> §4.18, US14 AC4, BR-CHT-03..04).
/// Joins <see cref="SqliteAmbientTransaction"/> when running inside <c>IUnitOfWork</c>.
/// </summary>
public sealed class SqliteMessageRepository : IMessageRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteMessageRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<MessageInsertResult> AddIdempotentAsync(Message message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        await using var insertCmd = lease.CreateCommand();
        insertCmd.CommandText = """
            INSERT INTO Messages (Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc)
            VALUES (@id, @conversationId, @senderId, @clientMessageId, @body, @sentAtUtc)
            ON CONFLICT (SenderId, ClientMessageId) DO NOTHING;
            """;
        insertCmd.Parameters.AddWithValue("@id", message.Id);
        insertCmd.Parameters.AddWithValue("@conversationId", message.ConversationId);
        insertCmd.Parameters.AddWithValue("@senderId", message.SenderId);
        insertCmd.Parameters.AddWithValue("@clientMessageId", message.ClientMessageId);
        insertCmd.Parameters.AddWithValue("@body", message.Body);
        insertCmd.Parameters.AddWithValue("@sentAtUtc", FormatUtc(message.SentAtUtc));

        var rowsAffected = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (rowsAffected > 0)
        {
            return new MessageInsertResult(message, Inserted: true);
        }

        await using var selectCmd = lease.CreateCommand();
        selectCmd.CommandText = """
            SELECT Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc
            FROM Messages
            WHERE SenderId = @senderId AND ClientMessageId = @clientMessageId
            LIMIT 1;
            """;
        selectCmd.Parameters.AddWithValue("@senderId", message.SenderId);
        selectCmd.Parameters.AddWithValue("@clientMessageId", message.ClientMessageId);

        await using var reader = await selectCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Failed to retrieve existing message after idempotency conflict.");
        }

        return new MessageInsertResult(MapMessage(reader), Inserted: false);
    }

    public async Task<IReadOnlyList<Message>> ListPageAsync(
        string conversationId,
        DateTime? beforeSentAtUtc,
        string? beforeId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Limit must be positive.");
        }

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();

        if (beforeSentAtUtc.HasValue && !string.IsNullOrWhiteSpace(beforeId))
        {
            cmd.CommandText = """
                SELECT Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc
                FROM Messages
                WHERE ConversationId = @conversationId
                  AND (SentAtUtc < @beforeSentAtUtc OR (SentAtUtc = @beforeSentAtUtc AND Id < @beforeId))
                ORDER BY SentAtUtc DESC, Id DESC
                LIMIT @limit;
                """;
            cmd.Parameters.AddWithValue("@beforeSentAtUtc", FormatUtc(beforeSentAtUtc.Value));
            cmd.Parameters.AddWithValue("@beforeId", beforeId.Trim());
        }
        else
        {
            cmd.CommandText = """
                SELECT Id, ConversationId, SenderId, ClientMessageId, Body, SentAtUtc
                FROM Messages
                WHERE ConversationId = @conversationId
                ORDER BY SentAtUtc DESC, Id DESC
                LIMIT @limit;
                """;
        }

        cmd.Parameters.AddWithValue("@conversationId", conversationId.Trim());
        cmd.Parameters.AddWithValue("@limit", limit);

        var messages = new List<Message>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            messages.Add(MapMessage(reader));
        }

        return messages;
    }

    private static Message MapMessage(SqliteDataReader reader) =>
        Message.Reconstitute(
            id: reader.GetString(0),
            conversationId: reader.GetString(1),
            senderId: reader.GetString(2),
            clientMessageId: reader.GetString(3),
            body: reader.GetString(4),
            sentAtUtc: DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));

    private static string FormatUtc(DateTime value)
    {
        var utc = value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
        return utc.ToString("O", CultureInfo.InvariantCulture);
    }
}
