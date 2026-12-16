using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    /// <summary>
    /// TASK OWNER: T12.1 (US12 — house rules model and API).
    /// SQLite implementation of <see cref="IHouseRuleRepository"/> over <c>HouseRuleVersion</c>.
    /// A save never overwrites: it appends the next version, so the history stays complete.
    /// It also copies the rules into the room's own columns (<c>RoomListing.QuietHours</c>... and
    /// <c>RulesVersion</c>) in the same transaction, because the room detail API (T03.1) reads them from there;
    /// that way the next read anywhere shows the new rules at once (US12 AC3).
    /// </summary>
    public sealed class HouseRuleRepository : IHouseRuleRepository
    {
        private readonly RentalDatabaseService _database;

        public HouseRuleRepository(RentalDatabaseService database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        /// <summary>Every saved version of the room's rules, newest first. Empty for an unknown room or one never edited.</summary>
        public async Task<List<HouseRuleVersion>> GetHistoryByRoomAsync(int roomId)
        {
            var versions = new List<HouseRuleVersion>();
            if (roomId <= 0)
            {
                return versions;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, RoomId, VersionNumber, QuietHours, GuestPolicy, CookingRules, ParkingRules, UpdatedAt
                FROM HouseRuleVersion
                WHERE RoomId = @RoomId
                ORDER BY VersionNumber DESC, Id DESC;";
            command.Parameters.AddWithValue("@RoomId", roomId);

            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                versions.Add(new HouseRuleVersion
                {
                    Id = Convert.ToInt32(reader["Id"], CultureInfo.InvariantCulture),
                    RoomId = Convert.ToInt32(reader["RoomId"], CultureInfo.InvariantCulture),
                    VersionNumber = Convert.ToInt32(reader["VersionNumber"], CultureInfo.InvariantCulture),
                    QuietHours = Convert.ToString(reader["QuietHours"], CultureInfo.InvariantCulture) ?? string.Empty,
                    GuestPolicy = Convert.ToString(reader["GuestPolicy"], CultureInfo.InvariantCulture) ?? string.Empty,
                    CookingRules = Convert.ToString(reader["CookingRules"], CultureInfo.InvariantCulture) ?? string.Empty,
                    ParkingRules = Convert.ToString(reader["ParkingRules"], CultureInfo.InvariantCulture) ?? string.Empty,
                    UpdatedAt = Convert.ToString(reader["UpdatedAt"], CultureInfo.InvariantCulture) ?? string.Empty,
                });
            }

            return versions;
        }

        /// <summary>
        /// Appends the rules as the room's next version and returns its id, or 0 when the room does not exist.
        /// <see cref="HouseRuleVersion.Id"/>, <c>VersionNumber</c> and <c>UpdatedAt</c> are filled in on success.
        /// The version number is worked out inside the INSERT itself, so two saves at once never share a number.
        /// </summary>
        public async Task<int> SaveNewVersionAsync(HouseRuleVersion ruleVersion)
        {
            ArgumentNullException.ThrowIfNull(ruleVersion);
            if (ruleVersion.RoomId <= 0)
            {
                throw new ArgumentException("RoomId must be greater than 0.", nameof(ruleVersion));
            }

            var quietHours = (ruleVersion.QuietHours ?? string.Empty).Trim();
            var guestPolicy = (ruleVersion.GuestPolicy ?? string.Empty).Trim();
            var cookingRules = (ruleVersion.CookingRules ?? string.Empty).Trim();
            var parkingRules = (ruleVersion.ParkingRules ?? string.Empty).Trim();
            var updatedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();

            int id;
            int version;
            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                // The next version is one above the newest of: the saved history and the room's own RulesVersion.
                insert.CommandText = @"
                    INSERT INTO HouseRuleVersion
                        (RoomId, VersionNumber, QuietHours, GuestPolicy, CookingRules, ParkingRules, UpdatedAt)
                    SELECT r.Id,
                           MAX(COALESCE((SELECT MAX(h.VersionNumber) FROM HouseRuleVersion h WHERE h.RoomId = r.Id), 0),
                               r.RulesVersion) + 1,
                           @QuietHours, @GuestPolicy, @CookingRules, @ParkingRules, @UpdatedAt
                    FROM RoomListing r
                    WHERE r.Id = @RoomId
                    RETURNING Id, VersionNumber;";
                insert.Parameters.AddWithValue("@RoomId", ruleVersion.RoomId);
                insert.Parameters.AddWithValue("@QuietHours", quietHours);
                insert.Parameters.AddWithValue("@GuestPolicy", guestPolicy);
                insert.Parameters.AddWithValue("@CookingRules", cookingRules);
                insert.Parameters.AddWithValue("@ParkingRules", parkingRules);
                insert.Parameters.AddWithValue("@UpdatedAt", updatedAt);

                await using var reader = await insert.ExecuteReaderAsync();
                if (!await reader.ReadAsync())
                {
                    return 0; // no such room; nothing was written, the transaction rolls back on dispose
                }

                id = Convert.ToInt32(reader["Id"], CultureInfo.InvariantCulture);
                version = Convert.ToInt32(reader["VersionNumber"], CultureInfo.InvariantCulture);
            }

            await using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = @"
                    UPDATE RoomListing
                    SET QuietHours = @QuietHours, GuestPolicy = @GuestPolicy,
                        CookingRules = @CookingRules, ParkingRules = @ParkingRules, RulesVersion = @Version
                    WHERE Id = @RoomId;";
                update.Parameters.AddWithValue("@RoomId", ruleVersion.RoomId);
                update.Parameters.AddWithValue("@QuietHours", quietHours);
                update.Parameters.AddWithValue("@GuestPolicy", guestPolicy);
                update.Parameters.AddWithValue("@CookingRules", cookingRules);
                update.Parameters.AddWithValue("@ParkingRules", parkingRules);
                update.Parameters.AddWithValue("@Version", version);
                await update.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();

            ruleVersion.Id = id;
            ruleVersion.VersionNumber = version;
            ruleVersion.QuietHours = quietHours;
            ruleVersion.GuestPolicy = guestPolicy;
            ruleVersion.CookingRules = cookingRules;
            ruleVersion.ParkingRules = parkingRules;
            ruleVersion.UpdatedAt = updatedAt;
            return id;
        }
    }
}
