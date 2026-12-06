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
    // Text filters (room type, keyword) ignore case for Vietnamese letters too ("ở ghép" = "Ở ghép"):
    // SQLite's LOWER()/LIKE only fold ASCII, so a connection-scoped function rtr_fold() does it in .NET.
    // ============================================================================
    public partial class RoomListingRepository
    {
        private const string FoldFunction = "rtr_fold";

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
            connection.CreateFunction<string?, string?>(FoldFunction, Fold, isDeterministic: true);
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
                // instr() matches literally, so "%" or "_" typed by the user are never wildcards.
                sql.Append($@"
                  AND (instr({FoldFunction}(Title), @Keyword) > 0
                       OR instr({FoldFunction}(Address), @Keyword) > 0
                       OR instr({FoldFunction}(Ward), @Keyword) > 0)");
                command.Parameters.AddWithValue("@Keyword", Fold(criteria.Keyword));
            }

            if (criteria.MinPrice.HasValue)
            {
                sql.Append(@"
                  AND MonthlyRent >= @MinPrice");
                // decimal is bound as TEXT by Microsoft.Data.Sqlite; bind a number so the comparison is numeric.
                command.Parameters.AddWithValue("@MinPrice", (double)criteria.MinPrice.Value);
            }

            if (criteria.MaxPrice.HasValue)
            {
                sql.Append(@"
                  AND MonthlyRent <= @MaxPrice");
                command.Parameters.AddWithValue("@MaxPrice", (double)criteria.MaxPrice.Value);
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
                sql.Append($@"
                  AND {FoldFunction}(RoomType) = @RoomType");
                command.Parameters.AddWithValue("@RoomType", Fold(criteria.RoomType));
            }

            if (criteria.MaxDistanceKm.HasValue)
            {
                sql.Append(@"
                  AND DistanceToCampusKm <= @MaxDistanceKm");
                command.Parameters.AddWithValue("@MaxDistanceKm", criteria.MaxDistanceKm.Value);
            }
        }

        /// <summary>
        /// Trims, normalizes to Unicode NFC (some keyboards send decomposed accents) and lowercases with the
        /// invariant culture, so "Ở GHÉP", "ở ghép" and "Ở ghép" compare equal. Null stays null.
        /// </summary>
        private static string? Fold(string? value) =>
            value?.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }
}
