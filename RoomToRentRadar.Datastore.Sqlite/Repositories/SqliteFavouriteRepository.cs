using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Datastore.Sqlite.Context;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Datastore.Sqlite.Repositories;

/// <summary>
/// SQLite storage of <see cref="Favourite"/> against the ERD §4.9 <c>Favourites</c> table
/// (US06 AC1–AC3, BR-FAV-01..04). All operations are scoped by <c>UserId</c> (anti-IDOR)
/// and join the ambient <see cref="SqliteAmbientTransaction"/> when a unit of work is active.
/// </summary>
public sealed class SqliteFavouriteRepository : IFavouriteRepository
{
    private readonly SqliteDbContext _dbContext;

    public SqliteFavouriteRepository(SqliteDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    public async Task<FavouriteAddOutcome> AddIdempotentAsync(
        Favourite favourite,
        int maxLimit,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(favourite);
        if (maxLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLimit), maxLimit, "Maximum limit must be positive.");
        }

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        if (await ExistsAsync(lease, favourite.UserId, favourite.RoomId, ct).ConfigureAwait(false))
        {
            return FavouriteAddOutcome.AlreadyExists;
        }

        await using var insertCmd = lease.CreateCommand();
        insertCmd.CommandText = """
            INSERT INTO Favourites (UserId, RoomId, CreatedAtUtc)
            SELECT @userId, @roomId, @createdAtUtc
            WHERE (SELECT COUNT(*) FROM Favourites WHERE UserId = @userId) < @maxLimit
            ON CONFLICT (UserId, RoomId) DO NOTHING;
            """;
        insertCmd.Parameters.AddWithValue("@userId", favourite.UserId);
        insertCmd.Parameters.AddWithValue("@roomId", favourite.RoomId);
        insertCmd.Parameters.AddWithValue("@createdAtUtc", favourite.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        insertCmd.Parameters.AddWithValue("@maxLimit", maxLimit);

        var rowsAffected = await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        if (rowsAffected > 0)
        {
            return FavouriteAddOutcome.Added;
        }

        // Re-check existence in case a concurrent request inserted the same (UserId, RoomId) first.
        if (await ExistsAsync(lease, favourite.UserId, favourite.RoomId, ct).ConfigureAwait(false))
        {
            return FavouriteAddOutcome.AlreadyExists;
        }

        return FavouriteAddOutcome.LimitExceeded;
    }

    public async Task RemoveAsync(string userId, string roomId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(roomId);

        using var lease = SqliteConnectionLease.Acquire(_dbContext);
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "DELETE FROM Favourites WHERE UserId = @userId AND RoomId = @roomId;";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@roomId", roomId);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<PagedResult<FavouriteRoomRow>> ListByUserAsync(
        string userId,
        int pageNumber,
        int pageSize,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        var safePageNumber = Math.Max(pageNumber, 1);
        var safePageSize = Math.Max(pageSize, 1);
        var offset = (long)(safePageNumber - 1) * safePageSize;

        using var lease = SqliteConnectionLease.Acquire(_dbContext);

        await using var countCmd = lease.CreateCommand();
        // BR-LST-04a, BR-FAV-01: keep Suspended/PendingReview/Rejected saved rooms visible so
        // users can see their status and unsave them to free their 200-item quota.
        countCmd.CommandText = """
            SELECT COUNT(*)
            FROM Favourites f
            INNER JOIN Rooms r ON r.Id = f.RoomId
            WHERE f.UserId = @userId;
            """;
        countCmd.Parameters.AddWithValue("@userId", userId);

        var totalCount = Convert.ToInt32(
            await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false),
            CultureInfo.InvariantCulture);

        if (totalCount == 0)
        {
            return new PagedResult<FavouriteRoomRow>(
                Array.Empty<FavouriteRoomRow>(),
                0,
                safePageNumber,
                safePageSize);
        }

        await using var listCmd = lease.CreateCommand();
        listCmd.CommandText = """
            SELECT f.RoomId, r.Title, r.MonthlyRentVnd, r.AreaM2, r.RoomType, r.Status,
                   (r.VerifiedAtUtc IS NOT NULL) AS IsVerified,
                   (SELECT p.ThumbPath FROM RoomPhotos p
                    WHERE p.RoomId = r.Id AND p.Kind = 'Standard'
                    ORDER BY p.SortOrder, p.Id LIMIT 1) AS CoverThumbPath,
                   r.Latitude, r.Longitude, r.PublishedAtUtc, f.CreatedAtUtc, r.Furnishing
            FROM Favourites f
            INNER JOIN Rooms r ON r.Id = f.RoomId
            WHERE f.UserId = @userId
            ORDER BY f.CreatedAtUtc DESC, f.RoomId ASC
            LIMIT @pageSize OFFSET @offset;
            """;
        listCmd.Parameters.AddWithValue("@userId", userId);
        listCmd.Parameters.AddWithValue("@pageSize", safePageSize);
        listCmd.Parameters.AddWithValue("@offset", offset);

        var items = new List<FavouriteRoomRow>();
        await using var reader = await listCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            items.Add(MapRow(reader));
        }

        return new PagedResult<FavouriteRoomRow>(
            items,
            totalCount,
            safePageNumber,
            safePageSize);
    }

    private static async Task<bool> ExistsAsync(
        SqliteConnectionLease lease,
        string userId,
        string roomId,
        CancellationToken ct)
    {
        await using var cmd = lease.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Favourites WHERE UserId = @userId AND RoomId = @roomId LIMIT 1;";
        cmd.Parameters.AddWithValue("@userId", userId);
        cmd.Parameters.AddWithValue("@roomId", roomId);

        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is not null && result is not DBNull;
    }

    private static FavouriteRoomRow MapRow(SqliteDataReader reader)
    {
        return new FavouriteRoomRow(
            RoomId: reader.GetString(0),
            Title: reader.GetString(1),
            MonthlyRentVnd: reader.GetInt64(2),
            AreaM2: reader.GetDouble(3),
            RoomType: Enum.Parse<RoomType>(reader.GetString(4), ignoreCase: false),
            Status: Enum.Parse<ListingStatus>(reader.GetString(5), ignoreCase: false),
            IsVerified: reader.GetInt64(6) != 0,
            CoverThumbPath: reader.IsDBNull(7) ? null : reader.GetString(7),
            Latitude: reader.GetDouble(8),
            Longitude: reader.GetDouble(9),
            PublishedAtUtc: reader.IsDBNull(10)
                ? null
                : DateTime.Parse(reader.GetString(10), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            SavedAtUtc: DateTime.Parse(reader.GetString(11), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
            Furnishing: reader.IsDBNull(12)
                ? null
                : Enum.Parse<Furnishing>(reader.GetString(12), ignoreCase: false));
    }
}
