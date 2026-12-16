using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.HouseRules;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using HouseRuleVersion = RoomToRentRadar.Models.HouseRuleVersion;
using RoomListing = RoomToRentRadar.Models.RoomListing;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US12 / T12.1 — "C" of the MVC Web API: structured house rules of a room.
    /// AC1: GET returns quiet hours, guest policy, cooking rules and parking rules.
    /// AC3: only the landlord who owns the room can save new rules (anyone else gets 403);
    /// each save is a new version and the next read returns it at once.
    /// The caller always comes from the JWT, never from the request body.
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

        /// <summary>GET /api/house-rules/{roomId} → 200 current rules | 400 bad id | 404 no such room. Public.</summary>
        [HttpGet("{roomId:int}")]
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
            return Ok(ToResponse(Current(room, history)));
        }

        /// <summary>GET /api/house-rules/{roomId}/history → 200 every version, newest first | 400 | 404. Public.</summary>
        [HttpGet("{roomId:int}/history")]
        [ProducesResponseType<HouseRulesHistoryResponse>(StatusCodes.Status200OK)]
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
            var versions = history.Count > 0
                ? history.Select(ToResponse).ToList()
                : [ToResponse(Current(room, history))];
            return Ok(new HouseRulesHistoryResponse(roomId, versions[0], versions));
        }

        /// <summary>
        /// PUT /api/house-rules/{roomId} → 200 the new version | 400 invalid rules | 401 no token |
        /// 403 not the room's landlord | 404 no such room | 409 a newer version exists (AC3).
        /// </summary>
        [HttpPut("{roomId:int}")]
        [Authorize]
        [ProducesResponseType<HouseRuleVersionResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> Save(int roomId, SaveHouseRulesRequest request)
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

            // AC3: only the landlord of this room.
            if (room.LandlordId != userId)
            {
                return StatusCode(StatusCodes.Status403Forbidden,
                    new ErrorResponse("Chỉ chủ trọ của phòng này mới được cập nhật nội quy."));
            }

            var history = await _rules.GetHistoryByRoomAsync(roomId);
            if (request.ExpectedVersion is { } expected && expected != Current(room, history).VersionNumber)
            {
                return Conflict(new ErrorResponse("Nội quy đã có phiên bản mới hơn. Hãy tải lại trước khi lưu."));
            }

            var rules = new HouseRuleVersion
            {
                RoomId = roomId,
                QuietHours = request.QuietHours,
                GuestPolicy = request.GuestPolicy,
                CookingRules = request.CookingRules,
                ParkingRules = request.ParkingRules,
            };
            if (await _rules.SaveNewVersionAsync(rules) <= 0)
            {
                return NotFound(new ErrorResponse("Không tìm thấy phòng trọ."));
            }

            return Ok(ToResponse(rules));
        }

        /// <summary>
        /// The rules in force: the newest saved version, or, for a room never edited, the rules stored with
        /// the room itself (the ones its detail screen shows).
        /// </summary>
        private static HouseRuleVersion Current(RoomListing room, IReadOnlyList<HouseRuleVersion> history) =>
            history.Count > 0
                ? history[0]
                : new HouseRuleVersion
                {
                    RoomId = room.Id,
                    VersionNumber = Math.Max(1, room.RulesVersion),
                    QuietHours = room.QuietHours,
                    GuestPolicy = room.GuestPolicy,
                    CookingRules = room.CookingRules,
                    ParkingRules = room.ParkingRules,
                    UpdatedAt = room.UpdatedAt,
                };

        private static HouseRuleVersionResponse ToResponse(HouseRuleVersion rules) => new(
            rules.RoomId, rules.VersionNumber, rules.QuietHours, rules.GuestPolicy,
            rules.CookingRules, rules.ParkingRules, rules.UpdatedAt);
    }
}
