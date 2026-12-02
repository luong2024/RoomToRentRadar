using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence for <c>Conversations</c> and <c>ConversationParticipants</c>
/// (<c>docs/erd.md</c> §4.16–4.17, US14, BR-CHT-01..02, -06).
/// Joins <see cref="SqliteAmbientTransaction"/> when running inside <c>IUnitOfWork</c>.
/// </summary>
public sealed class SqliteConversationRepository : IConversationRepository
{
    private const string SummarySelectFrom = """
        SELECT c.Id, c.CreatedAtUtc, c.LastMessageAtUtc, c.LastMessagePreview,
               (SELECT COUNT(*) FROM Messages m
                LEFT JOIN ConversationParticipants cp
                       ON cp.ConversationId = c.Id AND cp.UserId = @userId
                WHERE m.ConversationId = c.Id
                  AND m.SenderId <> @userId
                  AND (cp.LastReadAtUtc IS NULL OR m.SentAtUtc > cp.LastReadAtUtc)) AS UnreadCount,
               r.Id, r.Title,
               (SELECT p.ThumbPath FROM RoomPhotos p
                WHERE p.RoomId = r.Id AND p.Kind = 'Standard'
                ORDER BY p.SortOrder, p.Id LIMIT 1) AS CoverThumbPath,
               r.MonthlyRentVnd, r.Status, r.LastUpdatedAtUtc,
               u.Id, u.FullName, u.Role
        FROM Conversations c
        INNER JOIN Rooms r ON r.Id = c.RoomId
        INNER JOIN Users u ON u.Id = CASE WHEN c.StudentId = @userId THEN c.LandlordId ELSE c.StudentId END
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteConversationRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<ConversationStartResult> GetOrCreateAsync(Conversation conversation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversation);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        SqliteTransaction? localTransaction = lease.Transaction is null
            ? lease.Connection.BeginTransaction()
            : null;

        try
        {
            var activeTransaction = lease.Transaction ?? localTransaction;

            await using var insertCmd = lease.Connection.CreateCommand();
            insertCmd.Transaction = activeTransaction;
            insertCmd.CommandText = """
                INSERT INTO Conversations
                    (Id, RoomId, StudentId, LandlordId, CreatedAtUtc, LastMessageAtUtc, LastMessagePreview)
                VALUES
                    (@id, @roomId, @studentId, @landlordId, @createdAtUtc, @lastMessageAtUtc, @lastMessagePreview)
                ON CONFLICT (RoomId, StudentId) DO NOTHING;
                """;
            insertCmd.Parameters.AddWithValue("@id", conversation.Id);
            insertCmd.Parameters.AddWithValue("@roomId", conversation.RoomId);
            insertCmd.Parameters.AddWithValue("@studentId", conversation.StudentId);
            insertCmd.Parameters.AddWithValue("@landlordId", conversation.LandlordId);
            insertCmd.Parameters.AddWithValue("@createdAtUtc", FormatUtc(conversation.CreatedAtUtc));
            insertCmd.Parameters.AddWithValue("@lastMessageAtUtc",
                conversation.LastMessageAtUtc.HasValue ? FormatUtc(conversation.LastMessageAtUtc.Value) : DBNull.Value);
            insertCmd.Parameters.AddWithValue("@lastMessagePreview",
                (object?)conversation.LastMessagePreview ?? DBNull.Value);

            var rowsAffected = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            if (rowsAffected > 0)
            {
                await SeedParticipantAsync(lease.Connection, activeTransaction, conversation.Id, conversation.StudentId, ct)
                    .ConfigureAwait(false);
                await SeedParticipantAsync(lease.Connection, activeTransaction, conversation.Id, conversation.LandlordId, ct)
                    .ConfigureAwait(false);

                localTransaction?.Commit();
                return new ConversationStartResult(conversation, Created: true);
            }

            await using var selectCmd = lease.Connection.CreateCommand();
            selectCmd.Transaction = activeTransaction;
            selectCmd.CommandText = """
                SELECT Id, RoomId, StudentId, LandlordId, CreatedAtUtc, LastMessageAtUtc, LastMessagePreview
                FROM Conversations
                WHERE RoomId = @roomId AND StudentId = @studentId
                LIMIT 1;
                """;
            selectCmd.Parameters.AddWithValue("@roomId", conversation.RoomId);
            selectCmd.Parameters.AddWithValue("@studentId", conversation.StudentId);

            await using var reader = await selectCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                throw new InvalidOperationException("Failed to retrieve existing conversation after conflict.");
            }

            var existing = MapConversation(reader);
            localTransaction?.Commit();
            return new ConversationStartResult(existing, Created: false);
        }
        catch
        {
            localTransaction?.Rollback();
            throw;
        }
        finally
        {
            localTransaction?.Dispose();
        }
    }

    public async Task<Conversation?> GetByIdForParticipantAsync(string conversationId, string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT Id, RoomId, StudentId, LandlordId, CreatedAtUtc, LastMessageAtUtc, LastMessagePreview
            FROM Conversations
            WHERE Id = @id AND (StudentId = @userId OR LandlordId = @userId)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", conversationId.Trim());
        cmd.Parameters.AddWithValue("@userId", userId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? MapConversation(reader)
            : null;
    }

    public async Task<ConversationSummaryRow?> GetSummaryForParticipantAsync(string conversationId, string userId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = SummarySelectFrom + """
            
            WHERE c.Id = @conversationId AND (c.StudentId = @userId OR c.LandlordId = @userId)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@conversationId", conversationId.Trim());
        cmd.Parameters.AddWithValue("@userId", userId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false)
            ? MapSummaryRow(reader)
            : null;
    }

    public async Task<PagedResult<ConversationSummaryRow>> ListByParticipantAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var trimmedUserId = userId.Trim();
        var safePageNumber = Math.Max(pageNumber, 1);
        var safePageSize = Math.Max(pageSize, 1);
        var offset = (long)(safePageNumber - 1) * safePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        await using var countCmd = lease.CreateCommand();
        countCmd.CommandText = """
            SELECT COUNT(*)
            FROM Conversations
            WHERE StudentId = @userId OR LandlordId = @userId;
            """;
        countCmd.Parameters.AddWithValue("@userId", trimmedUserId);

        var totalCount = Convert.ToInt32(
            await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false),
            CultureInfo.InvariantCulture);

        if (totalCount == 0)
        {
            return new PagedResult<ConversationSummaryRow>(
                Array.Empty<ConversationSummaryRow>(),
                0,
                safePageNumber,
                safePageSize);
        }

        await using var listCmd = lease.CreateCommand();
        listCmd.CommandText = SummarySelectFrom + """
            
            WHERE c.StudentId = @userId OR c.LandlordId = @userId
            ORDER BY COALESCE(c.LastMessageAtUtc, c.CreatedAtUtc) DESC, c.Id ASC
            LIMIT @pageSize OFFSET @offset;
            """;
        listCmd.Parameters.AddWithValue("@userId", trimmedUserId);
        listCmd.Parameters.AddWithValue("@pageSize", safePageSize);
        listCmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<ConversationSummaryRow>();
        await using var reader = await listCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(MapSummaryRow(reader));
        }

        return new PagedResult<ConversationSummaryRow>(
            items,
            totalCount,
            safePageNumber,
            safePageSize);
    }

    public async Task UpdateLastMessageAsync(
        string conversationId,
        string lastMessagePreview,
        DateTime lastMessageAtUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(lastMessagePreview);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE Conversations
            SET LastMessagePreview = @preview,
                LastMessageAtUtc = @lastMessageAtUtc
            WHERE Id = @id;
            """;
        cmd.Parameters.AddWithValue("@id", conversationId.Trim());
        cmd.Parameters.AddWithValue("@preview", lastMessagePreview);
        cmd.Parameters.AddWithValue("@lastMessageAtUtc", FormatUtc(lastMessageAtUtc));

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<DateTime> UpsertLastReadAtAsync(
        string conversationId,
        string userId,
        DateTime lastReadAtUtc,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var trimmedConvId = conversationId.Trim();
        var trimmedUserId = userId.Trim();

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ConversationParticipants (ConversationId, UserId, LastReadAtUtc)
            VALUES (@conversationId, @userId, @lastReadAtUtc)
            ON CONFLICT (ConversationId, UserId) DO UPDATE SET
                LastReadAtUtc = CASE
                    WHEN ConversationParticipants.LastReadAtUtc IS NULL
                      OR excluded.LastReadAtUtc > ConversationParticipants.LastReadAtUtc
                    THEN excluded.LastReadAtUtc
                    ELSE ConversationParticipants.LastReadAtUtc
                END;
            SELECT LastReadAtUtc
            FROM ConversationParticipants
            WHERE ConversationId = @conversationId AND UserId = @userId
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@conversationId", trimmedConvId);
        cmd.Parameters.AddWithValue("@userId", trimmedUserId);
        cmd.Parameters.AddWithValue("@lastReadAtUtc", FormatUtc(lastReadAtUtc));

        var raw = (string)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        return ParseUtc(raw);
    }

    private static async Task SeedParticipantAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string conversationId,
        string userId,
        CancellationToken ct)
    {
        await using var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = """
            INSERT INTO ConversationParticipants (ConversationId, UserId, LastReadAtUtc)
            VALUES (@conversationId, @userId, NULL)
            ON CONFLICT (ConversationId, UserId) DO NOTHING;
            """;
        cmd.Parameters.AddWithValue("@conversationId", conversationId);
        cmd.Parameters.AddWithValue("@userId", userId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static Conversation MapConversation(SqliteDataReader reader) =>
        Conversation.Reconstitute(
            id: reader.GetString(0),
            roomId: reader.GetString(1),
            studentId: reader.GetString(2),
            landlordId: reader.GetString(3),
            createdAtUtc: ParseUtc(reader.GetString(4)),
            lastMessageAtUtc: reader.IsDBNull(5) ? null : ParseUtc(reader.GetString(5)),
            lastMessagePreview: reader.IsDBNull(6) ? null : reader.GetString(6));

    private static ConversationSummaryRow MapSummaryRow(SqliteDataReader reader) =>
        new(
            ConversationId: reader.GetString(0),
            CreatedAtUtc: ParseUtc(reader.GetString(1)),
            LastMessageAtUtc: reader.IsDBNull(2) ? null : ParseUtc(reader.GetString(2)),
            LastMessagePreview: reader.IsDBNull(3) ? null : reader.GetString(3),
            UnreadCount: reader.GetInt32(4),
            RoomId: reader.GetString(5),
            RoomTitle: reader.GetString(6),
            RoomCoverThumbPath: reader.IsDBNull(7) ? null : reader.GetString(7),
            RoomMonthlyRentVnd: reader.GetInt64(8),
            RoomStatus: Enum.Parse<ListingStatus>(reader.GetString(9), ignoreCase: false),
            RoomLastUpdatedAtUtc: ParseUtc(reader.GetString(10)),
            OtherPartyId: reader.GetString(11),
            OtherPartyDisplayName: reader.GetString(12),
            OtherPartyRole: Enum.Parse<UserRole>(reader.GetString(13), ignoreCase: false));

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

    private static DateTime ParseUtc(string raw) =>
        DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
