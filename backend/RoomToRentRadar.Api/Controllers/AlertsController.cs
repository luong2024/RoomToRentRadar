using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Alerts;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Data;
using RoomListing = RoomToRentRadar.Models.RoomListing;
using SavedSearchAlert = RoomToRentRadar.Models.SavedSearchAlert;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US08 / T08.1 — "C" of the MVC Web API: saved-search criteria and new-listing alert rules.
    /// Secured with JWT: caller identity always comes from the token (never from request body).
    /// Supports AC1 (save alert criteria), AC2 (matching listing badge), AC3 (pause/delete),
    /// and AC4 (max 3 alerts per saved search per day).
    /// </summary>
    [ApiController]
    [Route("api/alerts")]
    [Produces("application/json")]
    [Authorize]
    public sealed class AlertsController : ControllerBase
    {
        private readonly ISavedSearchAlertRepository _alerts;
        private readonly IRoomListingRepository _rooms;

        public AlertsController(ISavedSearchAlertRepository alerts, IRoomListingRepository rooms)
        {
            _alerts = alerts;
            _rooms = rooms;
        }

        /// <summary>GET /api/alerts → 200 list of saved-search alerts for the signed-in user.</summary>
        [HttpGet]
        [ProducesResponseType<IReadOnlyList<AlertResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> ListMine()
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            await SyncAsync(userId);
            var items = await _alerts.ListByUserAsync(userId);
            return Ok(items.Select(ToResponse).ToList());
        }

        /// <summary>POST /api/alerts → 201 created or 200 updated saved-search alert (AC1).</summary>
        [HttpPost]
        [ProducesResponseType<AlertResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<AlertResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Save(SaveAlertRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            if (ValidateBounds(request) is { } validationError)
            {
                return BadRequest(new ErrorResponse(validationError));
            }

            bool isUpdate = request.Id is > 0;
            SavedSearchAlert? existing = null;
            if (isUpdate)
            {
                var userAlerts = await _alerts.ListByUserAsync(userId);
                existing = userAlerts.FirstOrDefault(a => a.Id == request.Id!.Value);
                if (existing is null)
                {
                    return NotFound(new ErrorResponse("Không tìm thấy cảnh báo tìm kiếm cần cập nhật."));
                }
            }

            var entity = new SavedSearchAlert
            {
                Id = existing?.Id ?? 0,
                UserId = userId,
                Name = request.Name.Trim(),
                MinPrice = request.MinPrice,
                MaxPrice = request.MaxPrice,
                MinArea = request.MinArea,
                MaxDistanceKm = request.MaxDistanceKm,
                RoomType = string.IsNullOrWhiteSpace(request.RoomType) ? null : request.RoomType.Trim(),
                CenterLatitude = request.CenterLatitude,
                CenterLongitude = request.CenterLongitude,
                RadiusKm = request.RadiusKm,
                PolygonJson = string.IsNullOrWhiteSpace(request.PolygonJson) ? "[]" : request.PolygonJson.Trim(),
                IsEnabled = request.IsEnabled,
                AlertsSentToday = existing?.AlertsSentToday ?? 0,
                MaxDailyAlerts = SavedSearchAlertRepository.MaxAllowedDailyAlerts,
                CreatedAt = existing?.CreatedAt ?? DateTime.UtcNow.ToString("O"),
            };

            int savedId = await _alerts.SaveAlertAsync(entity);
            entity.Id = savedId;

            var response = ToResponse(entity);
            return isUpdate
                ? Ok(response)
                : CreatedAtAction(nameof(ListMine), new { id = savedId }, response);
        }

        /// <summary>PATCH /api/alerts/{id}/toggle → 200 toggled alert | 404 not found (AC3).</summary>
        [HttpPatch("{id:int}/toggle")]
        [ProducesResponseType<AlertResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Toggle(int id, ToggleAlertRequest request)
        {
            if (id <= 0)
            {
                return BadRequest(new ErrorResponse("Mã cảnh báo phải lớn hơn 0."));
            }

            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            var userAlerts = await _alerts.ListByUserAsync(userId);
            var target = userAlerts.FirstOrDefault(a => a.Id == id);
            if (target is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy cảnh báo tìm kiếm."));
            }

            await _alerts.ToggleAlertAsync(id, request.IsEnabled);
            target.IsEnabled = request.IsEnabled;

            return Ok(ToResponse(target));
        }

        /// <summary>DELETE /api/alerts/{id} → 204 deleted | 404 not found (AC3).</summary>
        [HttpDelete("{id:int}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Delete(int id)
        {
            if (id <= 0)
            {
                return BadRequest(new ErrorResponse("Mã cảnh báo phải lớn hơn 0."));
            }

            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            var userAlerts = await _alerts.ListByUserAsync(userId);
            if (!userAlerts.Any(a => a.Id == id))
            {
                return NotFound(new ErrorResponse("Không tìm thấy cảnh báo tìm kiếm."));
            }

            await _alerts.DeleteAlertAsync(id);
            return NoContent();
        }

        /// <summary>
        /// GET /api/alerts/matches → 200 matching verified rooms per enabled alert for badge display (AC2, AC4).
        /// </summary>
        [HttpGet("matches")]
        [ProducesResponseType<IReadOnlyList<AlertMatchBadgeResponse>>(StatusCodes.Status200OK)]
        public async Task<IActionResult> GetMatches()
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            await SyncAsync(userId);
            var userAlerts = await _alerts.ListByUserAsync(userId);
            var enabledAlerts = userAlerts.Where(a => a.IsEnabled).ToList();
            if (enabledAlerts.Count == 0)
            {
                return Ok(Array.Empty<AlertMatchBadgeResponse>());
            }

            var availableRooms = await ListPublishedRoomsAsync();
            var badges = new List<AlertMatchBadgeResponse>(enabledAlerts.Count);

            foreach (var alert in enabledAlerts)
            {
                var matched = availableRooms
                    .Where(room => SavedSearchAlertRepository.MatchesListing(alert, room))
                    .Select(ToCard)
                    .ToList();

                int maxDaily = Math.Min(
                    alert.MaxDailyAlerts > 0 ? alert.MaxDailyAlerts : SavedSearchAlertRepository.MaxAllowedDailyAlerts,
                    SavedSearchAlertRepository.MaxAllowedDailyAlerts);
                int remaining = Math.Max(0, maxDaily - alert.AlertsSentToday);

                badges.Add(new AlertMatchBadgeResponse(
                    alert.Id,
                    alert.Name,
                    matched.Count,
                    CanSendAlertToday: remaining > 0 && matched.Count > 0,
                    RemainingQuotaToday: remaining,
                    matched));
            }

            return Ok(badges);
        }

        /// <summary>GET /api/alerts/notifications → 200 new-listing alerts and unread count (AC2, AC4).</summary>
        [HttpGet("notifications")]
        [ProducesResponseType<AlertNotificationsResponse>(StatusCodes.Status200OK)]
        public async Task<IActionResult> GetNotifications()
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            await SyncAsync(userId);
            var items = _alerts is IAlertNotificationStore store
                ? await store.ListNotificationsAsync(userId)
                : new List<AlertNotification>();
            return Ok(new AlertNotificationsResponse(items.Count(item => !item.IsRead), items));
        }

        /// <summary>POST /api/alerts/notifications/read → 204, marks every alert of the caller as read.</summary>
        [HttpPost("notifications/read")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        public async Task<IActionResult> MarkNotificationsRead()
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            if (_alerts is IAlertNotificationStore store)
            {
                await store.MarkAllReadAsync(userId);
            }

            return NoContent();
        }

        private async Task SyncAsync(int userId)
        {
            if (_alerts is IAlertNotificationStore store)
            {
                await store.SyncNotificationsAsync(userId, await ListPublishedRoomsAsync(), DateTimeOffset.UtcNow);
            }
        }

        private async Task<List<RoomListing>> ListPublishedRoomsAsync()
        {
            const int pageSize = 100;
            var rooms = new List<RoomListing>();
            for (var page = 0; page < 50; page++)
            {
                var items = await _rooms.ListVerifiedRoomsAsync(page, pageSize);
                rooms.AddRange(items);
                if (items.Count < pageSize)
                {
                    break;
                }
            }

            return rooms;
        }

        private static string? ValidateBounds(SaveAlertRequest request)
        {
            if (request.MinPrice < 0 || request.MaxPrice < 0)
            {
                return "Khoảng giá thuê không được nhỏ hơn 0.";
            }

            if (request.MinPrice.HasValue && request.MaxPrice.HasValue && request.MinPrice > request.MaxPrice)
            {
                return "Giá tối thiểu không được lớn hơn giá tối đa.";
            }

            if (request.MinArea < 0)
            {
                return "Diện tích tối thiểu không được nhỏ hơn 0.";
            }

            if (request.MaxDistanceKm < 0)
            {
                return "Khoảng cách tối đa không được nhỏ hơn 0.";
            }

            if (request.RadiusKm < 0)
            {
                return "Bán kính tìm kiếm không được nhỏ hơn 0.";
            }

            return null;
        }

        private static AlertResponse ToResponse(SavedSearchAlert alert)
        {
            int maxDaily = Math.Min(
                alert.MaxDailyAlerts > 0 ? alert.MaxDailyAlerts : SavedSearchAlertRepository.MaxAllowedDailyAlerts,
                SavedSearchAlertRepository.MaxAllowedDailyAlerts);
            int remaining = Math.Max(0, maxDaily - alert.AlertsSentToday);

            return new AlertResponse(
                alert.Id,
                alert.Name,
                alert.MinPrice,
                alert.MaxPrice,
                alert.MinArea,
                alert.MaxDistanceKm,
                alert.RoomType,
                alert.CenterLatitude,
                alert.CenterLongitude,
                alert.RadiusKm,
                alert.PolygonJson,
                alert.IsEnabled,
                alert.AlertsSentToday,
                maxDaily,
                remaining,
                alert.CreatedAt);
        }

        private static RoomCardResponse ToCard(RoomListing room) => new(
            room.Id,
            room.Title,
            room.MonthlyRent,
            room.Area,
            room.DistanceToCampusKm,
            room.IsVerified,
            room.ThumbnailUrl,
            room.RoomType,
            room.Address,
            room.Ward,
            room.WalkMinutes,
            room.BusMinutes,
            room.MotorbikeMinutes);
    }
}
