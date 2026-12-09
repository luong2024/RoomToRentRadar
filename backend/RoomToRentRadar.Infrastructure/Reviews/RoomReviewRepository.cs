using Microsoft.Data.Sqlite;
using RoomToRentRadar.Data;

namespace RoomToRentRadar.Infrastructure.Reviews;

public sealed class RoomReviewRepository(DatabaseOptions databaseOptions) : IRoomReviewRepository
{
    public async Task<IReadOnlyList<RoomReviewSummary>> GetSummariesAsync(
        IReadOnlyList<int> roomIds, CancellationToken cancellationToken)
    {
        if (roomIds.Count == 0) return [];

        await using var connection = await OpenAsync(cancellationToken);
        return await ReadSummariesAsync(connection, roomIds, cancellationToken);
    }

    public async Task<RoomReviewSummary> SaveAsync(
        int roomId, int userId, int stars, CancellationToken cancellationToken, string? comment = null)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = connection.BeginTransaction();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO RoomReview (RoomId, UserId, Stars, UpdatedAt)
            VALUES ($roomId, $userId, $stars, $updatedAt)
            ON CONFLICT (RoomId, UserId) DO UPDATE SET
                Stars = excluded.Stars, UpdatedAt = excluded.UpdatedAt;
            """;
        command.Parameters.AddWithValue("$roomId", roomId);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$stars", stars);
        command.Parameters.AddWithValue("$updatedAt", DateTime.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(comment))
        {
            command.Parameters.Clear();
            command.CommandText = """
                INSERT INTO RoomReviewComment (RoomId, UserId, Comment) VALUES ($roomId, $userId, $comment)
                ON CONFLICT (RoomId, UserId) DO UPDATE SET Comment = excluded.Comment;
                """;
            command.Parameters.AddWithValue("$roomId", roomId);
            command.Parameters.AddWithValue("$userId", userId);
            command.Parameters.AddWithValue("$comment", comment);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return (await ReadSummariesAsync(connection, [roomId], cancellationToken))[0];
    }

    public async Task<RoomReviewComment?> GetLatestCommentAsync(int roomId, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.Stars, c.Comment
            FROM RoomReview r
            JOIN RoomReviewComment c ON c.RoomId = r.RoomId AND c.UserId = r.UserId
            WHERE r.RoomId = $roomId
            ORDER BY r.UpdatedAt DESC, r.UserId DESC
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$roomId", roomId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new RoomReviewComment(reader.GetInt32(0), reader.GetString(1))
            : null;
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var main = new SqliteConnectionStringBuilder(databaseOptions.ConnectionString);
        // Keep review data beside the main database, in the same Docker volume.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.ChangeExtension(Path.GetFullPath(main.DataSource), ".reviews.db3")
        };
        var connection = new SqliteConnection(connectionString.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = RoomReviewSchema.Create;
            await command.ExecuteNonQueryAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<List<RoomReviewSummary>> ReadSummariesAsync(
        SqliteConnection connection, IReadOnlyList<int> roomIds, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        var parameters = roomIds.Select((_, index) => $"$id{index}").ToArray();
        command.CommandText = $"""
            SELECT RoomId, AVG(Stars), COUNT(*)
            FROM RoomReview
            WHERE RoomId IN ({string.Join(", ", parameters)})
            GROUP BY RoomId;
            """;
        for (var index = 0; index < roomIds.Count; index++)
        {
            command.Parameters.AddWithValue(parameters[index], roomIds[index]);
        }

        var summaries = new List<RoomReviewSummary>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            summaries.Add(new RoomReviewSummary(reader.GetInt32(0), reader.GetDouble(1), reader.GetInt32(2)));
        }
        return summaries;
    }
}
