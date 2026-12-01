using System.Text;
using Microsoft.Data.Sqlite;
using RoomToRentRadar.Models;

namespace RoomToRentRadar.Data
{
    // ============================================================================
    // TASK OWNER: T05.1 (US05 — Build Multi-Filter Search Service)
    // Only T05.1 may edit this file. Override SearchAsync(RoomFilterCriteria criteria).
    // Acceptance Criteria:
    //   AC1: Filters include price range, area range, room type, and maximum distance to campus.
    //   AC2: Filters can be combined and results update within 1.5 seconds.
    //   AC3: Result count and active filters are supported cleanly.
    //   AC4: Clear filters restores the full list of Available & Verified rooms.
    // ============================================================================
    public partial class RoomListingRepository
    {
        private static readonly Dictionary<string, string> SearchOrderBy = new(StringComparer.OrdinalIgnoreCase)
        {
            [SortDistanceAsc] = "ORDER BY DistanceToCampusKm ASC, MonthlyRent ASC, Id ASC",
            [SortPriceAsc] = "ORDER BY MonthlyRent ASC, DistanceToCampusKm ASC, Id ASC",
            [SortPriceDesc] = "ORDER BY MonthlyRent DESC, DistanceToCampusKm ASC, Id ASC",
        };

        /// <summary>
        /// Searches Available + Verified rooms in SQLite combining all active criteria with AND.
        /// Unknown sort values fall back to <see cref="SortDistanceAsc"/>.
        /// </summary>
        public override async Task<List<RoomListing>> SearchAsync(RoomFilterCriteria criteria)
        {
            if (Database is null)
            {
                return await base.SearchAsync(criteria);
            }

            criteria ??= new RoomFilterCriteria();

            await using var connection = await Database.GetOpenConnectionAsync();
            await using var command = connection.CreateCommand();

            var sql = new StringBuilder(@"
                SELECT *
                FROM RoomListing
                WHERE Status = @Status AND IsVerified = 1");

            command.Parameters.AddWithValue("@Status", Constants.ListingStatuses.Available);

            AppendSearchFilters(sql, command, criteria);

            string orderByClause = SearchOrderBy.TryGetValue(criteria.SortBy?.Trim() ?? string.Empty, out var clause)
                ? clause
                : SearchOrderBy[SortDistanceAsc];

            sql.AppendLine();
            sql.Append(orderByClause);
            sql.Append(';');

            command.CommandText = sql.ToString();

            var results = new List<RoomListing>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                results.Add(MapRoomListing(reader));
            }

            return results;
        }

        private static void AppendSearchFilters(StringBuilder sql, SqliteCommand command, RoomFilterCriteria criteria)
        {
            if (!string.IsNullOrWhiteSpace(criteria.Keyword))
            {
                string escaped = EscapeLikePattern(criteria.Keyword.Trim());
                sql.Append(@"
                  AND (Title LIKE @Keyword ESCAPE '\'
                       OR Address LIKE @Keyword ESCAPE '\'
                       OR Ward LIKE @Keyword ESCAPE '\')");
                command.Parameters.AddWithValue("@Keyword", $"%{escaped}%");
            }

            if (criteria.MinPrice.HasValue)
            {
                sql.Append(@"
                  AND MonthlyRent >= @MinPrice");
                command.Parameters.AddWithValue("@MinPrice", criteria.MinPrice.Value);
            }

            if (criteria.MaxPrice.HasValue)
            {
                sql.Append(@"
                  AND MonthlyRent <= @MaxPrice");
                command.Parameters.AddWithValue("@MaxPrice", criteria.MaxPrice.Value);
            }

            if (criteria.MinArea.HasValue)
            {
                sql.Append(@"
                  AND Area >= @MinArea");
                command.Parameters.AddWithValue("@MinArea", criteria.MinArea.Value);
            }

            if (criteria.MaxArea.HasValue)
            {
                sql.Append(@"
                  AND Area <= @MaxArea");
                command.Parameters.AddWithValue("@MaxArea", criteria.MaxArea.Value);
            }

            if (!string.IsNullOrWhiteSpace(criteria.RoomType))
            {
                sql.Append(@"
                  AND LOWER(RoomType) = LOWER(@RoomType)");
                command.Parameters.AddWithValue("@RoomType", criteria.RoomType.Trim());
            }

            if (criteria.MaxDistanceKm.HasValue)
            {
                sql.Append(@"
                  AND DistanceToCampusKm <= @MaxDistanceKm");
                command.Parameters.AddWithValue("@MaxDistanceKm", criteria.MaxDistanceKm.Value);
            }
        }

        private static string EscapeLikePattern(string value) =>
            value
                .Replace(@"\", @"\\", StringComparison.Ordinal)
                .Replace("%", @"\%", StringComparison.Ordinal)
                .Replace("_", @"\_", StringComparison.Ordinal);
    }
}
