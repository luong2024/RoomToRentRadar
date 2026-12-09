using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Abstractions.Favorites;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US07 / T07.2: <see cref="IFavoriteRepository"/> for the MAUI app, backed by FavoritesController (T07.1):
    /// GET /api/favorites, PUT /api/favorites/{roomId} (add), DELETE /api/favorites/{roomId} (remove).
    /// - The list is stored per account on the server, so every device of the user sees the same one (AC2).
    /// - The server takes the user from the JWT (attached by AuthTokenHandler on the shared HttpClient), so the
    ///   <c>userId</c> parameters of the contract are ignored here.
    /// - PUT and DELETE can be repeated safely, so "undo" after a removal is just PUT again (AC4).
    /// Errors: throws <see cref="HttpRequestException"/> with a Vietnamese message; StatusCode = 401 when the user
    /// is not signed in, null when the server cannot be reached.
    /// </summary>
    public sealed class ApiFavoriteRepository : IFavoriteRepository
    {
        private const string BasePath = "api/favorites";

        private readonly HttpClient _http;
        private readonly ILogger<ApiFavoriteRepository> _logger;

        // Room ids last known to be favorites; used only by ToggleFavoriteAsync (the API has no toggle route).
        private readonly ConcurrentDictionary<int, byte> _knownFavorites = new();

        public ApiFavoriteRepository(HttpClient http, ILogger<ApiFavoriteRepository> logger)
        {
            _http = http;
            _logger = logger;
        }

        /// <summary>AC3: the signed-in user's favorites with the current rent and availability, newest first.</summary>
        public async Task<List<RoomListing>> GetFavoriteRoomsAsync(int userId)
        {
            using var response = await SendAsync(HttpMethod.Get, BasePath);
            await EnsureSuccessAsync(response, "Không tải được danh sách phòng yêu thích.");

            var items = await response.Content.ReadFromJsonAsync(FavoriteJsonContext.Default.ListFavoriteRoomDto)
                        ?? throw new HttpRequestException("Máy chủ trả về dữ liệu không hợp lệ.");

            var rooms = items.Select(ToRoomListing).ToList();
            _knownFavorites.Clear();
            foreach (var room in rooms)
            {
                _knownFavorites[room.Id] = 0;
            }

            return rooms;
        }

        /// <summary>
        /// AC1: adds the room. Returns true when the room is a favorite afterwards (also if it already was),
        /// false when the room does not exist or is not public (404).
        /// </summary>
        public async Task<bool> AddFavoriteAsync(int userId, int roomId)
        {
            if (roomId <= 0)
            {
                return false;
            }

            using var response = await SendAsync(HttpMethod.Put, RoomPath(roomId));
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                _knownFavorites.TryRemove(roomId, out _);
                return false;
            }

            await EnsureSuccessAsync(response, "Không lưu được phòng yêu thích.");
            _knownFavorites[roomId] = 0;
            return true;
        }

        /// <summary>AC1: removes the room. Returns true once the room is no longer a favorite (also if it was not).</summary>
        public async Task<bool> RemoveFavoriteAsync(int userId, int roomId)
        {
            if (roomId <= 0)
            {
                return false;
            }

            using var response = await SendAsync(HttpMethod.Delete, RoomPath(roomId));
            await EnsureSuccessAsync(response, "Không bỏ được phòng yêu thích.");
            _knownFavorites.TryRemove(roomId, out _);
            return true;
        }

        /// <summary>
        /// Flips the state using the last known list (call GetFavoriteRoomsAsync first) and returns the new state.
        /// Prefer Add/Remove from the UI: the heart already knows which one it wants.
        /// </summary>
        public async Task<bool> ToggleFavoriteAsync(int userId, int roomId)
        {
            if (_knownFavorites.ContainsKey(roomId))
            {
                await RemoveFavoriteAsync(userId, roomId);
                return false;
            }

            return await AddFavoriteAsync(userId, roomId);
        }

        private static string RoomPath(int roomId) =>
            string.Create(CultureInfo.InvariantCulture, $"{BasePath}/{roomId}");

        private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path)
        {
            try
            {
                using var request = new HttpRequestMessage(method, path);
                return await _http.SendAsync(request);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or WebException or IOException)
            {
                // Android's handler raises WebException/IOException; normalize so callers only catch HttpRequestException.
                _logger.LogWarning(ex, "{Method} {Path} could not reach the API.", method, path);
                throw new HttpRequestException("Không kết nối được máy chủ. Hãy kiểm tra mạng rồi thử lại.", ex);
            }
        }

        private async Task EnsureSuccessAsync(HttpResponseMessage response, string fallbackMessage)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var message = response.StatusCode == HttpStatusCode.Unauthorized
                ? "Bạn cần đăng nhập để dùng danh sách yêu thích."
                : await ReadErrorMessageAsync(response) ?? fallbackMessage;

            _logger.LogWarning("{Method} {Path} failed with {Status}: {Message}",
                response.RequestMessage?.Method, response.RequestMessage?.RequestUri, (int)response.StatusCode, message);
            throw new HttpRequestException(message, null, response.StatusCode);
        }

        private async Task<string?> ReadErrorMessageAsync(HttpResponseMessage response)
        {
            try
            {
                var error = await response.Content.ReadFromJsonAsync(FavoriteJsonContext.Default.FavoriteErrorDto);
                return string.IsNullOrWhiteSpace(error?.Message) ? null : error.Message;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                _logger.LogDebug(ex, "Error response without a JSON message.");
                return null;
            }
        }

        private static RoomListing ToRoomListing(FavoriteRoomDto dto) => new()
        {
            Id = dto.Id,
            Title = dto.Title ?? string.Empty,
            MonthlyRent = dto.MonthlyRent,
            Area = dto.Area,
            RoomType = dto.RoomType ?? string.Empty,
            Address = dto.Address ?? string.Empty,
            Ward = dto.Ward ?? string.Empty,
            DistanceToCampusKm = dto.DistanceToCampusKm,
            ThumbnailUrl = string.IsNullOrWhiteSpace(dto.ThumbnailUrl) ? "dotnet_bot.png" : dto.ThumbnailUrl,
            IsVerified = dto.IsVerified,
            Status = string.IsNullOrWhiteSpace(dto.Status) ? Constants.ListingStatuses.Available : dto.Status,
            UpdatedAt = dto.UpdatedAt ?? string.Empty,
            IsFavorite = true,
        };

        // ---------------------------------------------------------------- JSON (matches Api/Models/FavoriteModels.cs)

        internal sealed record FavoriteRoomDto(
            int Id,
            string? Title,
            decimal MonthlyRent,
            double Area,
            string? RoomType,
            string? Address,
            string? Ward,
            double DistanceToCampusKm,
            string? ThumbnailUrl,
            bool IsVerified,
            string? Status,
            bool IsAvailable,
            string? UpdatedAt);

        internal sealed record FavoriteErrorDto(string? Message);
    }

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(List<ApiFavoriteRepository.FavoriteRoomDto>))]
    [JsonSerializable(typeof(ApiFavoriteRepository.FavoriteErrorDto))]
    internal sealed partial class FavoriteJsonContext : JsonSerializerContext
    {
    }
}
