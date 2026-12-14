using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using HouseRuleVersion = RoomToRentRadar.Models.HouseRuleVersion;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US12 / T12.1 — "C" of the MVC Web API: versioned house rules for rental rooms.
    /// Supports retrieving current rules (AC1, AC2), retrieving version history, and creating/updating
    /// rules by Landlord owner or Admin (AC3) with JWT authorization and optimistic concurrency check.
    /// </summary>
    [ApiController]
    [Route("api/house-rules")]
    [Produces("application/json")]
    public sealed class HouseRulesController : ControllerBase
    {
        private readonly IHouseRuleRepository _rules;
        private readonly IRoomListingRepository _rooms;

        public HouseRulesController(IHouseRuleRepository rules, IRoomListingRepository rooms)
        {
            _rules = rules;
            _rooms = rooms;
        }

        /// <summary>GET /api/house-rules/{roomId} → 200 latest house rules | 400 invalid id | 404 room or rules not found.</summary>
        [HttpGet("{roomId:int}")]
        [AllowAnonymous]
        [ProducesResponseType<HouseRuleVersionResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetCurrent(int roomId)
        {
            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse("Mã phòng không hợp lệ."));
            }

            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy phòng trọ."));
            }

            var history = await _rules.GetHistoryByRoomAsync(roomId);
            if (history.Count == 0)
            {
                return NotFound(new ErrorResponse("Phòng trọ chưa có nội quy."));
            }

            return Ok(ToResponse(history[0], isCurrent: true));
        }

        /// <summary>GET /api/house-rules/{roomId}/history → 200 full version history | 400 invalid id | 404 room not found.</summary>
        [HttpGet("{roomId:int}/history")]
        [AllowAnonymous]
        [ProducesResponseType<HouseRuleHistoryResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetHistory(int roomId)
        {
            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse("Mã phòng không hợp lệ."));
            }

            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy phòng trọ."));
            }

            var history = await _rules.GetHistoryByRoomAsync(roomId);
            var mapped = history
                .Select((item, index) => ToResponse(item, isCurrent: index == 0))
                .ToList();

            return Ok(new HouseRuleHistoryResponse(
                roomId,
                mapped.Count > 0 ? mapped[0] : null,
                mapped));
        }

        /// <summary>POST /api/house-rules/{roomId} → 201 initial house rules | 401/403 auth | 404 room missing | 409 already exists.</summary>
        [HttpPost("{roomId:int}")]
        [Authorize(Roles = Constants.UserRoles.Landlord + "," + Constants.UserRoles.Admin)]
        [ProducesResponseType<HouseRuleVersionResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Create(int roomId, SaveHouseRuleRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse("Mã phòng không hợp lệ."));
            }

            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy phòng trọ."));
            }

            if (!CanManageRoom(room.LandlordId, userId))
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new ErrorResponse("Bạn không có quyền tạo nội quy cho phòng trọ này."));
            }

            var existing = await _rules.GetHistoryByRoomAsync(roomId);
            if (existing.Count > 0)
            {
                return Conflict(new ErrorResponse("Phòng trọ đã có nội quy. Vui lòng cập nhật để tạo phiên bản mới."));
            }

            var entity = BuildVersionEntity(roomId, request);
            await _rules.SaveNewVersionAsync(entity);

            var response = ToResponse(entity, isCurrent: true);
            return CreatedAtAction(nameof(GetCurrent), new { roomId }, response);
        }

        /// <summary>PUT /api/house-rules/{roomId} → 200 new version | 401/403 auth | 404 room missing | 409 version conflict.</summary>
        [HttpPut("{roomId:int}")]
        [Authorize(Roles = Constants.UserRoles.Landlord + "," + Constants.UserRoles.Admin)]
        [ProducesResponseType<HouseRuleVersionResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Update(int roomId, SaveHouseRuleRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse("Phiên đăng nhập không hợp lệ."));
            }

            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse("Mã phòng không hợp lệ."));
            }

            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null)
            {
                return NotFound(new ErrorResponse("Không tìm thấy phòng trọ."));
            }

            if (!CanManageRoom(room.LandlordId, userId))
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new ErrorResponse("Bạn không có quyền cập nhật nội quy cho phòng trọ này."));
            }

            var history = await _rules.GetHistoryByRoomAsync(roomId);
            var latestVersion = history.Count > 0 ? history[0].VersionNumber : 0;
            if (request.ExpectedVersion.HasValue && request.ExpectedVersion.Value != latestVersion)
            {
                return Conflict(new ErrorResponse("Nội quy đã được cập nhật lên phiên bản mới hơn. Vui lòng tải lại trước khi lưu."));
            }

            var entity = BuildVersionEntity(roomId, request);
            await _rules.SaveNewVersionAsync(entity);

            return Ok(ToResponse(entity, isCurrent: true));
        }

        private bool CanManageRoom(int landlordId, int callerUserId) =>
            User.IsInRole(Constants.UserRoles.Admin) || landlordId == callerUserId;

        private static HouseRuleVersion BuildVersionEntity(int roomId, SaveHouseRuleRequest request) => new()
        {
            RoomId = roomId,
            QuietHours = request.QuietHours.Trim(),
            GuestPolicy = request.GuestPolicy.Trim(),
            CookingRules = request.CookingRules.Trim(),
            ParkingRules = request.ParkingRules.Trim(),
            UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
        };

        private static HouseRuleVersionResponse ToResponse(HouseRuleVersion entity, bool isCurrent) => new(
            entity.Id,
            entity.RoomId,
            entity.VersionNumber,
            entity.QuietHours,
            entity.GuestPolicy,
            entity.CookingRules,
            entity.ParkingRules,
            entity.UpdatedAt,
            isCurrent);
    }
}
