using Microsoft.Data.Sqlite;
using RoomToRentRadar.Abstractions.Favorites;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    /// <summary>
    /// US07 / T07.1 — SQLite implementation of <see cref="IFavoriteRepository"/> (table FavoriteRoom).
    /// Favorites are stored per account on the server, so every device of the same user sees the same list (AC2).
    /// The userId always comes from the caller's JWT (FavoritesController), never from the request body.
    /// The table has no UNIQUE (UserId, RoomId) constraint, so each write is a single SQL statement that checks
    /// for an existing row itself: adding twice never creates a duplicate (AC4), and old duplicates are ignored on read.
    /// All SQL uses parameters to prevent SQL injection.
    /// </summary>
    public sealed class FavoriteRepository : IFavoriteRepository
    {
        private readonly RentalDatabaseService _database;

        public FavoriteRepository(RentalDatabaseService database)
        {
            _database = database;
        }

        /// <summary>
        /// AC3: the user's favorite rooms read live from RoomListing, so rent and Status are always the latest.
        /// Rooms that are no longer available stay in the list (the client shows their status); deleted rooms drop out.
        /// Newest favorite first.
        /// </summary>
        public async Task<List<RoomListing>> GetFavoriteRoomsAsync(int userId)
        {
            var rooms = new List<RoomListing>();
            if (userId <= 0)
            {
                return rooms;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT r.*
                FROM RoomListing r
                INNER JOIN (
                    SELECT RoomId, MAX(Id) AS LastFavoriteId
                    FROM FavoriteRoom
                    WHERE UserId = @UserId
                    GROUP BY RoomId
                ) f ON f.RoomId = r.Id
                ORDER BY f.LastFavoriteId DESC;";
            command.Parameters.AddWithValue("@UserId", userId);

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var room = RoomRowMapper.Map(reader);
                room.IsFavorite = true;
                rooms.Add(room);
            }

            return rooms;
        }

        /// <summary>
        /// Adds the room to the user's favorites. Safe to call again (AC4: undo after remove).
        /// Returns true only when a row was inserted; false when it was already a favorite or the room does not exist.
        /// </summary>
        public async Task<bool> AddFavoriteAsync(int userId, int roomId)
        {
            if (userId <= 0 || roomId <= 0)
            {
                return false;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            return await InsertIfMissingAsync(connection, userId, roomId);
        }

        /// <summary>
        /// Removes the room from the user's favorites (every copy, in case old data has duplicates). Safe to call again.
        /// Returns true when something was removed.
        /// </summary>
        public async Task<bool> RemoveFavoriteAsync(int userId, int roomId)
        {
            if (userId <= 0 || roomId <= 0)
            {
                return false;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            return await DeleteAsync(connection, userId, roomId);
        }

        /// <summary>
        /// Flips the favorite state and returns the new state (true = now a favorite).
        /// The HTTP API uses Add/Remove instead, because repeating a toggle (e.g. a retried request) flips it back.
        /// </summary>
        public async Task<bool> ToggleFavoriteAsync(int userId, int roomId)
        {
            if (userId <= 0 || roomId <= 0)
            {
                return false;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            if (await DeleteAsync(connection, userId, roomId))
            {
                return false;
            }

            return await InsertIfMissingAsync(connection, userId, roomId);
        }

        private static async Task<bool> InsertIfMissingAsync(SqliteConnection connection, int userId, int roomId)
        {
            await using var command = connection.CreateCommand();
            // One statement: SQLite runs it atomically, so two parallel adds cannot both insert.
            command.CommandText = @"
                INSERT INTO FavoriteRoom (UserId, RoomId, CreatedAt)
                SELECT @UserId, @RoomId, @CreatedAt
                WHERE EXISTS (SELECT 1 FROM RoomListing WHERE Id = @RoomId)
                  AND NOT EXISTS (SELECT 1 FROM FavoriteRoom WHERE UserId = @UserId AND RoomId = @RoomId);";
            command.Parameters.AddWithValue("@UserId", userId);
            command.Parameters.AddWithValue("@RoomId", roomId);
            command.Parameters.AddWithValue("@CreatedAt", DateTime.UtcNow.ToString("O"));

            return await command.ExecuteNonQueryAsync() > 0;
        }

        private static async Task<bool> DeleteAsync(SqliteConnection connection, int userId, int roomId)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM FavoriteRoom WHERE UserId = @UserId AND RoomId = @RoomId;";
            command.Parameters.AddWithValue("@UserId", userId);
            command.Parameters.AddWithValue("@RoomId", roomId);

            return await command.ExecuteNonQueryAsync() > 0;
        }

        /// <summary>
        /// Reuses the shared RoomListing row mapper (protected in RoomListingRepository) without editing that
        /// T02.1-owned file, so favorites map rooms exactly like the listing, detail and search APIs. Never instantiated.
        /// </summary>
        private sealed class RoomRowMapper : RoomListingRepository
        {
            private RoomRowMapper() : base(null!)
            {
            }

            public static RoomListing Map(SqliteDataReader reader) => MapRoomListing(reader);
        }
    }
}
