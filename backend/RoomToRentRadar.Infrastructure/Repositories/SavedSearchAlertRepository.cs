using System.Globalization;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    /// <summary>One in-app alert: a newly published room that matched a saved search (US08 AC2).</summary>
    public sealed record AlertNotification(
        int Id, int AlertId, string AlertName, int RoomId, string RoomTitle,
        decimal MonthlyRent, bool IsRead, string CreatedAt);

    /// <summary>Stored alerts and unread count. Lives here because the Core contract is locked.</summary>
    public interface IAlertNotificationStore
    {
        Task SyncNotificationsAsync(int userId, IReadOnlyList<RoomListing> publishedRooms, DateTimeOffset now);
        Task<List<AlertNotification>> ListNotificationsAsync(int userId);
        Task MarkAllReadAsync(int userId);
    }

    /// <summary>
    /// TASK OWNER: T08.1 (US08 — Build saved-search model and alert criteria API).
    /// SQLite implementation of <see cref="ISavedSearchAlertRepository"/> backed by <c>SavedSearchAlert</c>.
    /// Enforces AC1 (save alert criteria), AC2 (listing matching for alert badges),
    /// AC3 (pause/resume and delete), and AC4 (max 3 alerts per saved search per day).
    /// </summary>
    public sealed class SavedSearchAlertRepository : ISavedSearchAlertRepository, IAlertNotificationStore
    {
        public const int MaxAllowedDailyAlerts = 3;

        private readonly RentalDatabaseService _database;

        public SavedSearchAlertRepository(RentalDatabaseService database)
        {
            _database = database ?? throw new ArgumentNullException(nameof(database));
        }

        public async Task<List<SavedSearchAlert>> ListByUserAsync(int userId)
        {
            if (userId <= 0)
            {
                return new List<SavedSearchAlert>();
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, UserId, Name, MinPrice, MaxPrice, MinArea, MaxDistanceKm, RoomType,
                       CenterLatitude, CenterLongitude, RadiusKm, PolygonJson,
                       IsEnabled, AlertsSentToday, MaxDailyAlerts, CreatedAt
                FROM SavedSearchAlert
                WHERE UserId = @UserId
                ORDER BY Id DESC;";
            command.Parameters.AddWithValue("@UserId", userId);

            var results = new List<SavedSearchAlert>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(MapAlert(reader));
            }

            return results;
        }

        public async Task<SavedSearchAlert?> GetByIdAsync(int alertId)
        {
            if (alertId <= 0)
            {
                return null;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, UserId, Name, MinPrice, MaxPrice, MinArea, MaxDistanceKm, RoomType,
                       CenterLatitude, CenterLongitude, RadiusKm, PolygonJson,
                       IsEnabled, AlertsSentToday, MaxDailyAlerts, CreatedAt
                FROM SavedSearchAlert
                WHERE Id = @Id
                LIMIT 1;";
            command.Parameters.AddWithValue("@Id", alertId);

            await using var reader = await command.ExecuteReaderAsync();
            return await reader.ReadAsync() ? MapAlert(reader) : null;
        }

        public async Task<int> SaveAlertAsync(SavedSearchAlert alert)
        {
            ArgumentNullException.ThrowIfNull(alert);

            if (alert.UserId <= 0)
            {
                throw new ArgumentException("UserId must be greater than 0.", nameof(alert));
            }

            if (string.IsNullOrWhiteSpace(alert.Name))
            {
                throw new ArgumentException("Alert name is required.", nameof(alert));
            }

            // AC4: Never allow more than 3 alerts per saved search per day.
            int normalizedMaxDaily = alert.MaxDailyAlerts <= 0
                ? MaxAllowedDailyAlerts
                : Math.Min(alert.MaxDailyAlerts, MaxAllowedDailyAlerts);

            int sanitizedSentToday = Math.Clamp(alert.AlertsSentToday, 0, normalizedMaxDaily);
            string normalizedName = alert.Name.Trim();
            string normalizedPolygon = string.IsNullOrWhiteSpace(alert.PolygonJson) ? "[]" : alert.PolygonJson.Trim();
            string createdAt = string.IsNullOrWhiteSpace(alert.CreatedAt)
                ? DateTime.UtcNow.ToString("O")
                : alert.CreatedAt;

            alert.MaxDailyAlerts = normalizedMaxDaily;
            alert.AlertsSentToday = sanitizedSentToday;
            alert.Name = normalizedName;
            alert.PolygonJson = normalizedPolygon;
            alert.CreatedAt = createdAt;

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();

            if (alert.Id <= 0)
            {
                command.CommandText = @"
                    INSERT INTO SavedSearchAlert (
                        UserId, Name, MinPrice, MaxPrice, MinArea, MaxDistanceKm, RoomType,
                        CenterLatitude, CenterLongitude, RadiusKm, PolygonJson,
                        IsEnabled, AlertsSentToday, MaxDailyAlerts, CreatedAt
                    )
                    VALUES (
                        @UserId, @Name, @MinPrice, @MaxPrice, @MinArea, @MaxDistanceKm, @RoomType,
                        @CenterLatitude, @CenterLongitude, @RadiusKm, @PolygonJson,
                        @IsEnabled, @AlertsSentToday, @MaxDailyAlerts, @CreatedAt
                    );
                    SELECT last_insert_rowid();";
                BindCommonParameters(command, alert);
                command.Parameters.AddWithValue("@CreatedAt", alert.CreatedAt);

                var insertedId = Convert.ToInt32(await command.ExecuteScalarAsync());
                alert.Id = insertedId;
                return insertedId;
            }

            command.CommandText = @"
                UPDATE SavedSearchAlert
                SET Name = @Name,
                    MinPrice = @MinPrice,
                    MaxPrice = @MaxPrice,
                    MinArea = @MinArea,
                    MaxDistanceKm = @MaxDistanceKm,
                    RoomType = @RoomType,
                    CenterLatitude = @CenterLatitude,
                    CenterLongitude = @CenterLongitude,
                    RadiusKm = @RadiusKm,
                    PolygonJson = @PolygonJson,
                    IsEnabled = @IsEnabled,
                    AlertsSentToday = @AlertsSentToday,
                    MaxDailyAlerts = @MaxDailyAlerts
                WHERE Id = @Id AND UserId = @UserId;";
            command.Parameters.AddWithValue("@Id", alert.Id);
            BindCommonParameters(command, alert);

            int updated = await command.ExecuteNonQueryAsync();
            return updated > 0 ? alert.Id : 0;
        }

        public async Task<bool> ToggleAlertAsync(int alertId, bool isEnabled)
        {
            if (alertId <= 0)
            {
                return false;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                UPDATE SavedSearchAlert
                SET IsEnabled = @IsEnabled
                WHERE Id = @Id;";
            command.Parameters.AddWithValue("@Id", alertId);
            command.Parameters.AddWithValue("@IsEnabled", isEnabled ? 1 : 0);

            return await command.ExecuteNonQueryAsync() > 0;
        }

        public async Task<bool> DeleteAlertAsync(int alertId)
        {
            if (alertId <= 0)
            {
                return false;
            }

            await using var connection = await _database.GetOpenConnectionAsync();
            await EnsureNotificationTableAsync(connection);
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                DELETE FROM AlertNotification WHERE AlertId = @Id;
                DELETE FROM SavedSearchAlert WHERE Id = @Id;";
            command.Parameters.AddWithValue("@Id", alertId);

            return await command.ExecuteNonQueryAsync() > 0;
        }

        /// <summary>
        /// AC2 &amp; AC4: stores a notification for every room published after a saved search was created
        /// that matches it, at most 3 per saved search per day. A room is notified once per search;
        /// matches over the daily limit stay pending until a later day.
        /// </summary>
        public async Task SyncNotificationsAsync(int userId, IReadOnlyList<RoomListing> publishedRooms, DateTimeOffset now)
        {
            ArgumentNullException.ThrowIfNull(publishedRooms);
            var alerts = await ListByUserAsync(userId);
            if (alerts.Count == 0)
            {
                return;
            }

            // The day is counted in Vietnam time (UTC+7).
            var day = now.ToOffset(TimeSpan.FromHours(7)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            await using var connection = await _database.GetOpenConnectionAsync();
            await EnsureNotificationTableAsync(connection);
            await using var transaction = connection.BeginTransaction();

            foreach (var alert in alerts)
            {
                await using var count = connection.CreateCommand();
                count.Transaction = transaction;
                count.CommandText = "SELECT COUNT(*) FROM AlertNotification WHERE AlertId = @AlertId AND Day = @Day;";
                count.Parameters.AddWithValue("@AlertId", alert.Id);
                count.Parameters.AddWithValue("@Day", day);
                int sentToday = Convert.ToInt32(await count.ExecuteScalarAsync());

                var createdAt = ParseTime(alert.CreatedAt);
                var matches = publishedRooms
                    .Where(room => MatchesListing(alert, room) && ParseTime(room.UpdatedAt) > createdAt)
                    .OrderBy(room => ParseTime(room.UpdatedAt));

                foreach (var room in matches)
                {
                    if (sentToday >= MaxAllowedDailyAlerts)
                    {
                        break;
                    }

                    await using var insert = connection.CreateCommand();
                    insert.Transaction = transaction;
                    insert.CommandText = @"
                        INSERT OR IGNORE INTO AlertNotification (AlertId, UserId, RoomId, Day, IsRead, CreatedAt)
                        VALUES (@AlertId, @UserId, @RoomId, @Day, 0, @CreatedAt);";
                    insert.Parameters.AddWithValue("@AlertId", alert.Id);
                    insert.Parameters.AddWithValue("@UserId", userId);
                    insert.Parameters.AddWithValue("@RoomId", room.Id);
                    insert.Parameters.AddWithValue("@Day", day);
                    insert.Parameters.AddWithValue("@CreatedAt", now.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
                    sentToday += await insert.ExecuteNonQueryAsync();
                }

                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE SavedSearchAlert SET AlertsSentToday = @Sent WHERE Id = @Id;";
                update.Parameters.AddWithValue("@Sent", sentToday);
                update.Parameters.AddWithValue("@Id", alert.Id);
                await update.ExecuteNonQueryAsync();
            }

            await transaction.CommitAsync();
        }

        public async Task<List<AlertNotification>> ListNotificationsAsync(int userId)
        {
            await using var connection = await _database.GetOpenConnectionAsync();
            await EnsureNotificationTableAsync(connection);
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT n.Id, n.AlertId, a.Name, n.RoomId, r.Title, r.MonthlyRent, n.IsRead, n.CreatedAt
                FROM AlertNotification n
                JOIN SavedSearchAlert a ON a.Id = n.AlertId
                JOIN RoomListing r ON r.Id = n.RoomId
                WHERE n.UserId = @UserId
                ORDER BY n.Id DESC;";
            command.Parameters.AddWithValue("@UserId", userId);

            var results = new List<AlertNotification>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(new AlertNotification(
                    reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetInt32(3),
                    reader.GetString(4), Convert.ToDecimal(reader.GetValue(5)), reader.GetInt32(6) != 0,
                    reader.GetString(7)));
            }

            return results;
        }

        public async Task MarkAllReadAsync(int userId)
        {
            await using var connection = await _database.GetOpenConnectionAsync();
            await EnsureNotificationTableAsync(connection);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE AlertNotification SET IsRead = 1 WHERE UserId = @UserId;";
            command.Parameters.AddWithValue("@UserId", userId);
            await command.ExecuteNonQueryAsync();
        }

        private static async Task EnsureNotificationTableAsync(SqliteConnection connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS AlertNotification (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    AlertId INTEGER NOT NULL,
                    UserId INTEGER NOT NULL,
                    RoomId INTEGER NOT NULL,
                    Day TEXT NOT NULL,
                    IsRead INTEGER NOT NULL DEFAULT 0,
                    CreatedAt TEXT NOT NULL,
                    UNIQUE (AlertId, RoomId)
                );";
            await command.ExecuteNonQueryAsync();
        }

        private static DateTimeOffset ParseTime(string value) =>
            DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)
                ? time
                : DateTimeOffset.MinValue;
        public static bool MatchesListing(SavedSearchAlert alert, RoomListing listing)
        {
            if (alert is null || listing is null || !alert.IsEnabled)
            {
                return false;
            }

            if (!listing.IsVerified ||
                !string.Equals(listing.Status, Constants.ListingStatuses.Available, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (alert.MinPrice.HasValue && listing.MonthlyRent < alert.MinPrice.Value)
                return false;
            if (alert.MaxPrice.HasValue && listing.MonthlyRent > alert.MaxPrice.Value)
                return false;
            if (alert.MinArea.HasValue && listing.Area < alert.MinArea.Value)
                return false;
            if (alert.MaxDistanceKm.HasValue && listing.DistanceToCampusKm > alert.MaxDistanceKm.Value)
                return false;
            if (!string.IsNullOrWhiteSpace(alert.RoomType) &&
                !string.Equals(listing.RoomType, alert.RoomType.Trim(), StringComparison.OrdinalIgnoreCase))
                return false;

            if (alert.CenterLatitude.HasValue && alert.CenterLongitude.HasValue && alert.RadiusKm.HasValue)
            {
                double distanceFromCenter = HaversineKm(
                    alert.CenterLatitude.Value,
                    alert.CenterLongitude.Value,
                    listing.Latitude,
                    listing.Longitude);
                if (distanceFromCenter > alert.RadiusKm.Value)
                    return false;
            }

            return true;
        }

        private static void BindCommonParameters(SqliteCommand command, SavedSearchAlert alert)
        {
            command.Parameters.AddWithValue("@UserId", alert.UserId);
            command.Parameters.AddWithValue("@Name", alert.Name);
            command.Parameters.AddWithValue("@MinPrice", (object?)alert.MinPrice ?? DBNull.Value);
            command.Parameters.AddWithValue("@MaxPrice", (object?)alert.MaxPrice ?? DBNull.Value);
            command.Parameters.AddWithValue("@MinArea", (object?)alert.MinArea ?? DBNull.Value);
            command.Parameters.AddWithValue("@MaxDistanceKm", (object?)alert.MaxDistanceKm ?? DBNull.Value);
            command.Parameters.AddWithValue("@RoomType", string.IsNullOrWhiteSpace(alert.RoomType) ? DBNull.Value : alert.RoomType.Trim());
            command.Parameters.AddWithValue("@CenterLatitude", (object?)alert.CenterLatitude ?? DBNull.Value);
            command.Parameters.AddWithValue("@CenterLongitude", (object?)alert.CenterLongitude ?? DBNull.Value);
            command.Parameters.AddWithValue("@RadiusKm", (object?)alert.RadiusKm ?? DBNull.Value);
            command.Parameters.AddWithValue("@PolygonJson", alert.PolygonJson);
            command.Parameters.AddWithValue("@IsEnabled", alert.IsEnabled ? 1 : 0);
            command.Parameters.AddWithValue("@AlertsSentToday", alert.AlertsSentToday);
            command.Parameters.AddWithValue("@MaxDailyAlerts", alert.MaxDailyAlerts);
        }

        private static SavedSearchAlert MapAlert(SqliteDataReader reader) => new()
        {
            Id = Convert.ToInt32(reader["Id"]),
            UserId = Convert.ToInt32(reader["UserId"]),
            Name = Convert.ToString(reader["Name"]) ?? string.Empty,
            MinPrice = reader["MinPrice"] is DBNull ? null : Convert.ToDecimal(reader["MinPrice"]),
            MaxPrice = reader["MaxPrice"] is DBNull ? null : Convert.ToDecimal(reader["MaxPrice"]),
            MinArea = reader["MinArea"] is DBNull ? null : Convert.ToDouble(reader["MinArea"]),
            MaxDistanceKm = reader["MaxDistanceKm"] is DBNull ? null : Convert.ToDouble(reader["MaxDistanceKm"]),
            RoomType = reader["RoomType"] is DBNull ? null : Convert.ToString(reader["RoomType"]),
            CenterLatitude = reader["CenterLatitude"] is DBNull ? null : Convert.ToDouble(reader["CenterLatitude"]),
            CenterLongitude = reader["CenterLongitude"] is DBNull ? null : Convert.ToDouble(reader["CenterLongitude"]),
            RadiusKm = reader["RadiusKm"] is DBNull ? null : Convert.ToDouble(reader["RadiusKm"]),
            PolygonJson = Convert.ToString(reader["PolygonJson"]) ?? "[]",
            IsEnabled = Convert.ToInt32(reader["IsEnabled"]) != 0,
            AlertsSentToday = Convert.ToInt32(reader["AlertsSentToday"]),
            MaxDailyAlerts = Convert.ToInt32(reader["MaxDailyAlerts"]),
            CreatedAt = Convert.ToString(reader["CreatedAt"]) ?? string.Empty
        };

        private static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
        {
            const double earthRadiusKm = 6371.0;
            double dLat = (lat2 - lat1) * Math.PI / 180.0;
            double dLon = (lon2 - lon1) * Math.PI / 180.0;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                       Math.Cos(lat1 * Math.PI / 180.0) * Math.Cos(lat2 * Math.PI / 180.0) *
                       Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return earthRadiusKm * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }
    }
}
