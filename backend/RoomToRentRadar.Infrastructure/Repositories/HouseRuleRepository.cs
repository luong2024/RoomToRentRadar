using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    /// <summary>
    /// US12 / T12.1 — SQLite implementation of <see cref="IHouseRuleRepository"/> (table HouseRuleVersion).
    /// Every update inserts a new row with an incremented <c>VersionNumber</c> so previous versions are never lost.
    /// All SQL uses parameterized queries via <see cref="RentalDatabaseService"/>.
    /// </summary>
    public sealed class HouseRuleRepository : IHouseRuleRepository
    {
        private readonly RentalDatabaseService _database;

        public HouseRuleRepository(RentalDatabaseService database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        /// <summary>
        /// Returns all house rule versions for <paramref name="roomId"/>, newest version first.
        /// </summary>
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
                versions.Add(MapVersion(reader));
            }

            return versions;
        }

        /// <summary>
        /// Inserts a new versioned house rule record for <see cref="HouseRuleVersion.RoomId"/>.
        /// Computes <c>VersionNumber = MAX(VersionNumber) + 1</c> inside a transaction to preserve history.
        /// </summary>
        public async Task<int> SaveNewVersionAsync(HouseRuleVersion ruleVersion)
        {
            ArgumentNullException.ThrowIfNull(ruleVersion);
            if (ruleVersion.RoomId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(ruleVersion), "RoomId phải lớn hơn 0.");
            }

            var updatedAt = string.IsNullOrWhiteSpace(ruleVersion.UpdatedAt)
                ? DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                : ruleVersion.UpdatedAt.Trim();

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();

            int nextVersion;
            await using (var maxCommand = connection.CreateCommand())
            {
                maxCommand.Transaction = (SqliteTransaction)transaction;
                maxCommand.CommandText = @"
                    SELECT COALESCE(MAX(VersionNumber), 0)
                    FROM HouseRuleVersion
                    WHERE RoomId = @RoomId;";
                maxCommand.Parameters.AddWithValue("@RoomId", ruleVersion.RoomId);
                nextVersion = Convert.ToInt32(await maxCommand.ExecuteScalarAsync(), CultureInfo.InvariantCulture) + 1;
            }

            int newId;
            await using (var insertCommand = connection.CreateCommand())
            {
                insertCommand.Transaction = (SqliteTransaction)transaction;
                insertCommand.CommandText = @"
                    INSERT INTO HouseRuleVersion
                        (RoomId, VersionNumber, QuietHours, GuestPolicy, CookingRules, ParkingRules, UpdatedAt)
                    VALUES
                        (@RoomId, @VersionNumber, @QuietHours, @GuestPolicy, @CookingRules, @ParkingRules, @UpdatedAt);
                    SELECT last_insert_rowid();";
                insertCommand.Parameters.AddWithValue("@RoomId", ruleVersion.RoomId);
                insertCommand.Parameters.AddWithValue("@VersionNumber", nextVersion);
                insertCommand.Parameters.AddWithValue("@QuietHours", ruleVersion.QuietHours?.Trim() ?? string.Empty);
                insertCommand.Parameters.AddWithValue("@GuestPolicy", ruleVersion.GuestPolicy?.Trim() ?? string.Empty);
                insertCommand.Parameters.AddWithValue("@CookingRules", ruleVersion.CookingRules?.Trim() ?? string.Empty);
                insertCommand.Parameters.AddWithValue("@ParkingRules", ruleVersion.ParkingRules?.Trim() ?? string.Empty);
                insertCommand.Parameters.AddWithValue("@UpdatedAt", updatedAt);
                newId = Convert.ToInt32(await insertCommand.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
            }

            await transaction.CommitAsync();

            ruleVersion.Id = newId;
            ruleVersion.VersionNumber = nextVersion;
            ruleVersion.UpdatedAt = updatedAt;
            return newId;
        }

        private static HouseRuleVersion MapVersion(SqliteDataReader reader) => new()
        {
            Id = Convert.ToInt32(reader["Id"], CultureInfo.InvariantCulture),
            RoomId = Convert.ToInt32(reader["RoomId"], CultureInfo.InvariantCulture),
            VersionNumber = Convert.ToInt32(reader["VersionNumber"], CultureInfo.InvariantCulture),
            QuietHours = Convert.ToString(reader["QuietHours"], CultureInfo.InvariantCulture) ?? string.Empty,
            GuestPolicy = Convert.ToString(reader["GuestPolicy"], CultureInfo.InvariantCulture) ?? string.Empty,
            CookingRules = Convert.ToString(reader["CookingRules"], CultureInfo.InvariantCulture) ?? string.Empty,
            ParkingRules = Convert.ToString(reader["ParkingRules"], CultureInfo.InvariantCulture) ?? string.Empty,
            UpdatedAt = Convert.ToString(reader["UpdatedAt"], CultureInfo.InvariantCulture) ?? string.Empty,
        };
    }
}
