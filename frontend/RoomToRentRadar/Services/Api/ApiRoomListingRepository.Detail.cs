using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Services.Api
{
    /// <summary>
    /// US03 / T03.2: room detail calls of <see cref="ApiRoomListingRepository"/>, backed by RoomDetailController (T03.1).
    /// - GetByIdAsync        → GET /api/rooms/{id}          (AC1 full detail, AC2 status + updatedAt)
    /// - GetSimilarRoomsAsync → GET /api/rooms/{id}/similar (AC3 suggestions when the room is no longer available)
    /// AC4: the landlord phone arrives already masked by the server for guests; AuthTokenHandler sends the JWT when
    /// the user is signed in, so the full number is returned only then. The app never unmasks anything itself.
    /// </summary>
    public partial class ApiRoomListingRepository
    {
        /// <summary>Returns the room, or null when the API answers 404 (missing or not verified) or the id is invalid.</summary>
        public async Task<RoomListing?> GetByIdAsync(int roomId)
        {
            if (roomId <= 0)
            {
                return null;
            }

            var path = string.Create(CultureInfo.InvariantCulture, $"api/rooms/{roomId}");
            try
            {
                using var response = await _http.GetAsync(path);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return null;
                }

                await EnsureSuccessAsync(response, path, "Không tải được chi tiết phòng.");

                var detail = await response.Content.ReadFromJsonAsync(RoomDetailJsonContext.Default.RoomDetailDto)
                             ?? throw new JsonException("Empty room detail response.");
                return ToRoomListing(detail);
            }
            catch (Exception ex) when (IsNetworkFailure(ex) && ex is not HttpRequestException)
            {
                throw new HttpRequestException("Không kết nối được máy chủ.", ex);
            }
        }

        /// <summary>
        /// AC3: similar rooms chosen by the server (same ward first, then closest rent).
        /// <paramref name="ward"/> and <paramref name="targetRent"/> are part of the shared contract but the API reads
        /// them from the excluded room itself, so only the id and limit are sent.
        /// </summary>
        public async Task<List<RoomListing>> GetSimilarRoomsAsync(int excludeRoomId, string ward, decimal targetRent, int limit = 3)
        {
            if (excludeRoomId <= 0)
            {
                return [];
            }

            var path = string.Create(CultureInfo.InvariantCulture,
                $"api/rooms/{excludeRoomId}/similar?limit={Math.Clamp(limit, 1, 20)}");
            try
            {
                using var response = await _http.GetAsync(path);
                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return [];
                }

                await EnsureSuccessAsync(response, path, "Không tải được phòng tương tự.");

                var cards = await response.Content.ReadFromJsonAsync(RoomDetailJsonContext.Default.ListRoomCardDto)
                            ?? [];
                return cards.Select(ToRoomListing).ToList();
            }
            catch (Exception ex) when (IsNetworkFailure(ex) && ex is not HttpRequestException)
            {
                throw new HttpRequestException("Không kết nối được máy chủ.", ex);
            }
        }

        private async Task EnsureSuccessAsync(HttpResponseMessage response, string path, string fallbackMessage)
        {
            if (response.IsSuccessStatusCode)
            {
                return;
            }

            var message = await ReadErrorMessageAsync(response);
            _logger.LogWarning("GET {Path} failed with {Status}: {Message}", path, (int)response.StatusCode, message);
            throw new HttpRequestException(message ?? fallbackMessage, null, response.StatusCode);
        }

        /// <summary>Detail DTO → domain model (amenities → AmenitiesCsv, house rules → rule fields).</summary>
        private static RoomListing ToRoomListing(RoomDetailDto d) => new()
        {
            Id = d.Id,
            Title = d.Title ?? string.Empty,
            Description = d.Description ?? string.Empty,
            MonthlyRent = d.MonthlyRent,
            Deposit = d.Deposit,
            Area = d.Area,
            RoomType = d.RoomType ?? string.Empty,
            AmenitiesCsv = string.Join(", ", d.Amenities ?? []),
            Address = d.Address ?? string.Empty,
            Ward = d.Ward ?? string.Empty,
            Latitude = d.Latitude,
            Longitude = d.Longitude,
            DistanceToCampusKm = d.DistanceToCampusKm,
            WalkMinutes = d.WalkMinutes,
            BusMinutes = d.BusMinutes,
            MotorbikeMinutes = d.MotorbikeMinutes,
            ThumbnailUrl = string.IsNullOrWhiteSpace(d.ThumbnailUrl) ? "dotnet_bot.png" : d.ThumbnailUrl,
            IsVerified = d.IsVerified,
            Status = d.Status ?? string.Empty,
            UpdatedAt = d.UpdatedAt ?? string.Empty,
            LandlordName = d.Landlord?.Name ?? string.Empty,
            LandlordPhone = d.Landlord?.Phone ?? string.Empty, // masked by the server for guests (AC4)
            QuietHours = d.HouseRules?.QuietHours ?? string.Empty,
            GuestPolicy = d.HouseRules?.GuestPolicy ?? string.Empty,
            CookingRules = d.HouseRules?.CookingRules ?? string.Empty,
            ParkingRules = d.HouseRules?.ParkingRules ?? string.Empty,
            RulesVersion = d.HouseRules?.Version ?? 1,
        };
    }

    // ---- JSON contract of RoomDetailController (backend/RoomToRentRadar.Api/Models/RoomDetailModels.cs) ----

    internal sealed record RoomDetailDto(
        int Id, string? Title, string? Description, decimal MonthlyRent, decimal Deposit, double Area, string? RoomType,
        List<string>? Amenities, string? Address, string? Ward, double Latitude, double Longitude,
        double DistanceToCampusKm, int WalkMinutes, int BusMinutes, int MotorbikeMinutes, string? ThumbnailUrl,
        bool IsVerified, string? Status, bool IsAvailable, string? StatusMessage, string? UpdatedAt,
        LandlordContactDto? Landlord, HouseRulesDto? HouseRules, List<RoomCardDto>? SimilarRooms);

    internal sealed record LandlordContactDto(string? Name, string? Phone, bool IsPhoneMasked);

    internal sealed record HouseRulesDto(
        string? QuietHours, string? GuestPolicy, string? CookingRules, string? ParkingRules, int Version);

    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(RoomDetailDto))]
    [JsonSerializable(typeof(List<RoomCardDto>))]
    internal sealed partial class RoomDetailJsonContext : JsonSerializerContext
    {
    }
}
