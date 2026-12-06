using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US05 / T05.2: <see cref="SearchAsync"/> of <see cref="ApiRoomListingRepository"/>, backed by
    /// RoomSearchController (T05.1), GET /api/rooms/search.
    /// AC1: only the filters that are set are sent (price range, area range, room type, max distance, keyword).
    /// AC2: the server combines them with AND; the page debounces calls so results follow the user's edits quickly.
    /// AC4: an empty <see cref="RoomFilterCriteria"/> sends no filter, so the full Available + Verified list returns.
    /// A 400 from the API (e.g. min &gt; max, unknown sort) becomes an HttpRequestException carrying the server's
    /// Vietnamese message; network failures become "Không kết nối được máy chủ.".
    /// </summary>
    public partial class ApiRoomListingRepository
    {
        public async Task<List<RoomListing>> SearchAsync(RoomFilterCriteria criteria)
        {
            var path = BuildSearchPath(criteria ?? new RoomFilterCriteria());
            try
            {
                using var response = await _http.GetAsync(path);
                await EnsureSuccessAsync(response, path, "Không tìm được phòng theo bộ lọc.");

                var result = await response.Content.ReadFromJsonAsync(RoomSearchJsonContext.Default.RoomSearchResultDto)
                             ?? throw new JsonException("Empty search response.");
                return (result.Items ?? []).Select(ToRoomListing).ToList();
            }
            catch (Exception ex) when (IsNetworkFailure(ex) && ex is not HttpRequestException)
            {
                throw new HttpRequestException("Không kết nối được máy chủ.", ex);
            }
        }

        /// <summary>Query string with invariant-culture numbers (a Vietnamese phone would otherwise send "1,5").</summary>
        internal static string BuildSearchPath(RoomFilterCriteria criteria)
        {
            var query = new StringBuilder("api/rooms/search?sortBy=")
                .Append(Uri.EscapeDataString(string.IsNullOrWhiteSpace(criteria.SortBy) ? "DistanceAsc" : criteria.SortBy.Trim()));

            void Add(string name, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    query.Append('&').Append(name).Append('=').Append(Uri.EscapeDataString(value.Trim()));
                }
            }

            Add("keyword", criteria.Keyword);
            Add("minPrice", criteria.MinPrice?.ToString(CultureInfo.InvariantCulture));
            Add("maxPrice", criteria.MaxPrice?.ToString(CultureInfo.InvariantCulture));
            Add("minArea", criteria.MinArea?.ToString(CultureInfo.InvariantCulture));
            Add("maxArea", criteria.MaxArea?.ToString(CultureInfo.InvariantCulture));
            Add("roomType", criteria.RoomType);
            Add("maxDistanceKm", criteria.MaxDistanceKm?.ToString(CultureInfo.InvariantCulture));
            return query.ToString();
        }
    }

    // ---- JSON contract of RoomSearchController (backend/RoomToRentRadar.Api/Models/RoomSearchModels.cs) ----
    // Only the fields the app uses; the result count is Items.Count and active filters come from the criteria.

    internal sealed record RoomSearchResultDto(int TotalCount, int ActiveFilterCount, string? SortBy, List<RoomCardDto>? Items);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(RoomSearchResultDto))]
    internal sealed partial class RoomSearchJsonContext : JsonSerializerContext
    {
    }
}
