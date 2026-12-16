using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

public sealed class SqliteAssistantConversationRepository : IAssistantConversationRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteAssistantConversationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<AssistantConversation?> GetByIdForUserAsync(
        string conversationId,
        string userId,
        CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            SELECT Id, UserId, Title, CreatedAtUtc, UpdatedAtUtc, Version
            FROM AssistantConversations
            WHERE Id = @id AND UserId = @userId;
            """;
        cmd.Parameters.AddWithValue("@id", conversationId);
        cmd.Parameters.AddWithValue("@userId", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return ReadConversation(reader);
    }

    public async Task<(IReadOnlyList<AssistantConversation> Items, int TotalCount)> ListForUserAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        int totalCount;
        await using (var countCmd = lease.Connection.CreateCommand())
        {
            countCmd.Transaction = lease.Transaction;
            countCmd.CommandText = """
                SELECT COUNT(*)
                FROM AssistantConversations
                WHERE UserId = @userId;
                """;
            countCmd.Parameters.AddWithValue("@userId", userId);
            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        if (totalCount == 0)
        {
            return (Array.Empty<AssistantConversation>(), 0);
        }

        var items = new List<AssistantConversation>();
        await using (var listCmd = lease.Connection.CreateCommand())
        {
            listCmd.Transaction = lease.Transaction;
            listCmd.CommandText = """
                SELECT Id, UserId, Title, CreatedAtUtc, UpdatedAtUtc, Version
                FROM AssistantConversations
                WHERE UserId = @userId
                ORDER BY UpdatedAtUtc DESC, Id DESC
                LIMIT @limit OFFSET @offset;
                """;
            listCmd.Parameters.AddWithValue("@userId", userId);
            listCmd.Parameters.AddWithValue("@limit", pageSize);
            listCmd.Parameters.AddWithValue("@offset", (pageNumber - 1) * pageSize);

            await using var reader = await listCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                items.Add(ReadConversation(reader));
            }
        }

        return (items, totalCount);
    }

    public async Task<(IReadOnlyList<AssistantMessage> Items, int TotalCount)> ListMessagesAsync(
        string conversationId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        int totalCount;
        await using (var countCmd = lease.Connection.CreateCommand())
        {
            countCmd.Transaction = lease.Transaction;
            countCmd.CommandText = """
                SELECT COUNT(*)
                FROM AssistantMessages
                WHERE ConversationId = @conversationId;
                """;
            countCmd.Parameters.AddWithValue("@conversationId", conversationId);
            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }

        if (totalCount == 0)
        {
            return (Array.Empty<AssistantMessage>(), 0);
        }

        var items = new List<AssistantMessage>();
        await using (var listCmd = lease.Connection.CreateCommand())
        {
            listCmd.Transaction = lease.Transaction;
            listCmd.CommandText = """
                SELECT Id, ConversationId, Sender, Content, ClientActionsJson, PendingActionId, CreatedAtUtc
                FROM AssistantMessages
                WHERE ConversationId = @conversationId
                ORDER BY CreatedAtUtc ASC, Id ASC
                LIMIT @limit OFFSET @offset;
                """;
            listCmd.Parameters.AddWithValue("@conversationId", conversationId);
            listCmd.Parameters.AddWithValue("@limit", pageSize);
            listCmd.Parameters.AddWithValue("@offset", (pageNumber - 1) * pageSize);

            await using var reader = await listCmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                items.Add(ReadMessage(reader));
            }
        }

        return (items, totalCount);
    }

    public async Task<IReadOnlyList<AssistantMessage>> GetRecentMessagesAsync(
        string conversationId,
        int maxCount,
        CancellationToken ct = default)
    {
        if (maxCount <= 0)
        {
            return Array.Empty<AssistantMessage>();
        }

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        var items = new List<AssistantMessage>();
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            SELECT Id, ConversationId, Sender, Content, ClientActionsJson, PendingActionId, CreatedAtUtc
            FROM AssistantMessages
            WHERE ConversationId = @conversationId
            ORDER BY CreatedAtUtc DESC, Id DESC
            LIMIT @limit;
            """;
        cmd.Parameters.AddWithValue("@conversationId", conversationId);
        cmd.Parameters.AddWithValue("@limit", maxCount);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            items.Add(ReadMessage(reader));
        }

        items.Reverse();
        return items;
    }

    public async Task AddConversationAsync(AssistantConversation conversation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            INSERT INTO AssistantConversations (Id, UserId, Title, CreatedAtUtc, UpdatedAtUtc, Version)
            VALUES (@id, @userId, @title, @createdAtUtc, @updatedAtUtc, @version);
            """;
        cmd.Parameters.AddWithValue("@id", conversation.Id);
        cmd.Parameters.AddWithValue("@userId", conversation.UserId);
        cmd.Parameters.AddWithValue("@title", conversation.Title);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(conversation.CreatedAtUtc));
        cmd.Parameters.AddWithValue("@updatedAtUtc", FormatUtc(conversation.UpdatedAtUtc));
        cmd.Parameters.AddWithValue("@version", conversation.Version);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpdateConversationAsync(AssistantConversation conversation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            UPDATE AssistantConversations
            SET Title = @title,
                UpdatedAtUtc = @updatedAtUtc,
                Version = @version
            WHERE Id = @id AND UserId = @userId AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", conversation.Id);
        cmd.Parameters.AddWithValue("@userId", conversation.UserId);
        cmd.Parameters.AddWithValue("@title", conversation.Title);
        cmd.Parameters.AddWithValue("@updatedAtUtc", FormatUtc(conversation.UpdatedAtUtc));
        cmd.Parameters.AddWithValue("@version", conversation.Version);
        cmd.Parameters.AddWithValue("@expectedVersion", conversation.Version - 1);

        var rows = await cmd.ExecuteNonQueryAsync(ct);
        if (rows != 1)
        {
            throw new ConcurrencyConflictException(
                $"Assistant conversation '{conversation.Id}' was modified concurrently.");
        }
    }

    public async Task AddMessageAsync(AssistantMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.Connection.CreateCommand();
        cmd.Transaction = lease.Transaction;
        cmd.CommandText = """
            INSERT INTO AssistantMessages
                (Id, ConversationId, Sender, Content, ClientActionsJson, PendingActionId, CreatedAtUtc)
            VALUES
                (@id, @conversationId, @sender, @content, @clientActionsJson, @pendingActionId, @createdAtUtc);
            """;
        cmd.Parameters.AddWithValue("@id", message.Id);
        cmd.Parameters.AddWithValue("@conversationId", message.ConversationId);
        cmd.Parameters.AddWithValue("@sender", message.Sender.ToString());
        cmd.Parameters.AddWithValue("@content", message.Content);
        cmd.Parameters.AddWithValue("@clientActionsJson", (object?)message.ClientActionsJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@pendingActionId", (object?)message.PendingActionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(message.CreatedAtUtc));

        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static AssistantConversation ReadConversation(SqliteDataReader reader) =>
        AssistantConversation.Rehydrate(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            ParseUtc(reader.GetString(3)),
            ParseUtc(reader.GetString(4)),
            reader.GetInt32(5));

    private static AssistantMessage ReadMessage(SqliteDataReader reader) =>
        AssistantMessage.Rehydrate(
            reader.GetString(0),
            reader.GetString(1),
            Enum.Parse<AssistantMessageSender>(reader.GetString(2), ignoreCase: true),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            ParseUtc(reader.GetString(6)));

    private static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseUtc(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}
