using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite persistence for <see cref="RoomReview"/> against the <c>RoomReviews</c> table (US16 AC1–AC4).
/// Mutations are scoped by <c>StudentId</c> (anti-IDOR) and enforce optimistic concurrency via <c>Version</c>.
/// </summary>
public sealed class SqliteRoomReviewRepository : IRoomReviewRepository
{
    private const string SelectColumns = """
        Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version
        """;

    private readonly SqliteDbContext _dbContext;

    public SqliteRoomReviewRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<RoomReview?> GetByIdAsync(string reviewId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reviewId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM RoomReviews
            WHERE Id = @id
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", reviewId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapReview(reader) : null;
    }

    public async Task<RoomReview?> GetByRoomAndStudentAsync(
        string roomId,
        string studentId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = $"""
            SELECT {SelectColumns}
            FROM RoomReviews
            WHERE RoomId = @roomId AND StudentId = @studentId
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@roomId", roomId.Trim());
        cmd.Parameters.AddWithValue("@studentId", studentId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapReview(reader) : null;
    }

    public async Task AddAsync(RoomReview review, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(review);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RoomReviews (
                Id, RoomId, StudentId, Rating, Comment, CreatedAtUtc, UpdatedAtUtc, Version
            ) VALUES (
                @id, @roomId, @studentId, @rating, @comment, @createdAtUtc, @updatedAtUtc, @version
            );
            """;
        cmd.Parameters.AddWithValue("@id", review.Id);
        cmd.Parameters.AddWithValue("@roomId", review.RoomId);
        cmd.Parameters.AddWithValue("@studentId", review.StudentId);
        cmd.Parameters.AddWithValue("@rating", review.Rating);
        cmd.Parameters.AddWithValue("@comment", (object?)review.Comment ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAtUtc", review.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@updatedAtUtc", review.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@version", review.Version);

        try
        {
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.SqliteExtendedErrorCode == 2067)
        {
            throw new ConcurrencyConflictException(
                $"Student '{review.StudentId}' has already reviewed room '{review.RoomId}'.");
        }
    }

    public async Task UpdateAsync(RoomReview review, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(review);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            UPDATE RoomReviews
            SET Rating = @rating,
                Comment = @comment,
                UpdatedAtUtc = @updatedAtUtc,
                Version = Version + 1
            WHERE Id = @id AND StudentId = @studentId AND Version = @expectedVersion;
            """;
        cmd.Parameters.AddWithValue("@id", review.Id);
        cmd.Parameters.AddWithValue("@studentId", review.StudentId);
        cmd.Parameters.AddWithValue("@rating", review.Rating);
        cmd.Parameters.AddWithValue("@comment", (object?)review.Comment ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@updatedAtUtc", review.UpdatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@expectedVersion", review.Version);

        var affected = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (affected == 0)
        {
            throw new ConcurrencyConflictException(
                $"RoomReview '{review.Id}' was modified concurrently or does not exist for student '{review.StudentId}'.");
        }
    }

    public async Task DeleteAsync(string reviewId, string studentId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reviewId);
        ArgumentException.ThrowIfNullOrWhiteSpace(studentId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "DELETE FROM RoomReviews WHERE Id = @id AND StudentId = @studentId;";
        cmd.Parameters.AddWithValue("@id", reviewId.Trim());
        cmd.Parameters.AddWithValue("@studentId", studentId.Trim());

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<RoomRatingSummary> GetSummaryByRoomIdAsync(string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = """
            SELECT
                SUM(CASE WHEN Rating = 5 THEN 1 ELSE 0 END),
                SUM(CASE WHEN Rating = 4 THEN 1 ELSE 0 END),
                SUM(CASE WHEN Rating = 3 THEN 1 ELSE 0 END),
                SUM(CASE WHEN Rating = 2 THEN 1 ELSE 0 END),
                SUM(CASE WHEN Rating = 1 THEN 1 ELSE 0 END)
            FROM RoomReviews
            WHERE RoomId = @roomId;
            """;
        cmd.Parameters.AddWithValue("@roomId", roomId.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (!await reader.ReadAsync(ct).ConfigureAwait(false) || reader.IsDBNull(0))
        {
            return RoomRatingSummary.Empty;
        }

        return RoomRatingSummary.FromCounts(
            fiveStars: reader.GetInt32(0),
            fourStars: reader.GetInt32(1),
            threeStars: reader.GetInt32(2),
            twoStars: reader.GetInt32(3),
            oneStar: reader.GetInt32(4));
    }

    public async Task<PagedResult<RoomReviewReadRow>> ListByRoomAsync(
        string roomId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        var page = PageRequest.Normalize(pageNumber, pageSize);
        var normalizedRoomId = roomId.Trim();

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        int totalCount;
        await using (var countCmd = lease.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(1) FROM RoomReviews WHERE RoomId = @roomId;";
            countCmd.Parameters.AddWithValue("@roomId", normalizedRoomId);
            totalCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        if (totalCount == 0)
        {
            return PagedResultFactory.Empty<RoomReviewReadRow>(page);
        }

        var items = new List<RoomReviewReadRow>();
        await using (var listCmd = lease.CreateCommand())
        {
            listCmd.CommandText = """
                SELECT
                    r.Id,
                    r.RoomId,
                    r.StudentId,
                    u.FullName,
                    r.Rating,
                    r.Comment,
                    r.CreatedAtUtc,
                    r.UpdatedAtUtc,
                    r.Version
                FROM RoomReviews r
                INNER JOIN Users u ON u.Id = r.StudentId
                WHERE r.RoomId = @roomId
                ORDER BY r.CreatedAtUtc DESC, r.Id DESC
                LIMIT @limit OFFSET @offset;
                """;
            listCmd.Parameters.AddWithValue("@roomId", normalizedRoomId);
            listCmd.Parameters.AddWithValue("@limit", page.Take);
            listCmd.Parameters.AddWithValue("@offset", page.Skip);

            await using var reader = await listCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                items.Add(new RoomReviewReadRow(
                    Id: reader.GetString(0),
                    RoomId: reader.GetString(1),
                    StudentId: reader.GetString(2),
                    StudentName: reader.GetString(3),
                    Rating: reader.GetInt32(4),
                    Comment: reader.IsDBNull(5) ? null : reader.GetString(5),
                    CreatedAtUtc: ParseUtc(reader.GetString(6)),
                    UpdatedAtUtc: ParseUtc(reader.GetString(7)),
                    Version: reader.GetInt32(8)));
            }
        }

        return PagedResultFactory.Create(items, totalCount, page);
    }

    private static RoomReview MapReview(SqliteDataReader reader) =>
        RoomReview.Rehydrate(
            id: reader.GetString(0),
            roomId: reader.GetString(1),
            studentId: reader.GetString(2),
            rating: reader.GetInt32(3),
            comment: reader.IsDBNull(4) ? null : reader.GetString(4),
            createdAtUtc: ParseUtc(reader.GetString(5)),
            updatedAtUtc: ParseUtc(reader.GetString(6)),
            version: reader.GetInt32(7));

    private static DateTime ParseUtc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind).ToUniversalTime();
}
