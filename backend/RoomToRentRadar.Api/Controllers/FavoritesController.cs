using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Favorites;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
// "Models" alone resolves to RoomToRentRadar.Api.Models inside this project, so alias the domain type.
using RoomListing = RoomToRentRadar.Models.RoomListing;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US07 / T07.1 — "C" of the MVC Web API: the signed-in user's favorite rooms.
    /// The user always comes from the JWT ("sub"), never from the URL or body, so nobody can read or change
    /// another account's favorites. The list is stored on the server, so every device sees the same one (AC2).
    /// AC1: PUT adds, DELETE removes; both are a single small SQL statement.
    /// AC3: GET returns the current rent and availability of each room.
    /// AC4: PUT and DELETE are idempotent (same result when repeated), so "remove then add again" works for undo.
    /// There is no toggle route on purpose: a retried toggle would flip the state back.
    /// </summary>
    [ApiController]
    [Route("api/favorites")]
    [Produces("application/json")]
    [Authorize]
    public sealed class FavoritesController : ControllerBase
    {
        private const string InvalidTokenMessage = "Token không hợp lệ.";
        private const string InvalidRoomIdMessage = "Mã phòng không hợp lệ.";
        private const string RoomNotFoundMessage = "Không tìm thấy phòng trọ.";

        private readonly IFavoriteRepository _favorites;
        private readonly IRoomListingRepository _rooms;
        private readonly ILogger<FavoritesController> _logger;

        public FavoritesController(
            IFavoriteRepository favorites,
            IRoomListingRepository rooms,
            ILogger<FavoritesController> logger)
        {
            _favorites = favorites;
            _rooms = rooms;
            _logger = logger;
        }

        /// <summary>GET /api/favorites → 200 the caller's favorites, newest first | 401 no or invalid token.</summary>
        [HttpGet]
        [ProducesResponseType<IReadOnlyList<FavoriteRoomResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetMine()
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse(InvalidTokenMessage));
            }

            var rooms = await _favorites.GetFavoriteRoomsAsync(userId);
            return Ok(rooms.Select(ToResponse).ToList());
        }

        /// <summary>
        /// PUT /api/favorites/{roomId} → 200 { roomId, isFavorite: true }, also when it was already a favorite
        /// | 400 invalid id | 401 | 404 room not found or not public (not verified, same rule as the detail API).
        /// </summary>
        [HttpPut("{roomId:int}")]
        [ProducesResponseType<FavoriteStateResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> Add(int roomId)
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse(InvalidTokenMessage));
            }

            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse(InvalidRoomIdMessage));
            }

            var room = await _rooms.GetByIdAsync(roomId);
            if (room is null || !room.IsVerified)
            {
                return NotFound(new ErrorResponse(RoomNotFoundMessage));
            }

            var added = await _favorites.AddFavoriteAsync(userId, roomId);
            _logger.LogDebug("User {UserId} favorite room {RoomId} (new row: {Added}).", userId, roomId, added);
            return Ok(new FavoriteStateResponse(roomId, IsFavorite: true));
        }

        /// <summary>
        /// DELETE /api/favorites/{roomId} → 200 { roomId, isFavorite: false }, also when it was not a favorite
        /// | 400 invalid id | 401.
        /// </summary>
        [HttpDelete("{roomId:int}")]
        [ProducesResponseType<FavoriteStateResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Remove(int roomId)
        {
            if (!AuthController.TryGetUserId(User, out var userId))
            {
                return Unauthorized(new ErrorResponse(InvalidTokenMessage));
            }

            if (roomId <= 0)
            {
                return BadRequest(new ErrorResponse(InvalidRoomIdMessage));
            }

            var removed = await _favorites.RemoveFavoriteAsync(userId, roomId);
            _logger.LogDebug("User {UserId} unfavorite room {RoomId} (row removed: {Removed}).", userId, roomId, removed);
            return Ok(new FavoriteStateResponse(roomId, IsFavorite: false));
        }

        private static FavoriteRoomResponse ToResponse(RoomListing room) => new(
            room.Id,
            room.Title,
            room.MonthlyRent,
            room.Area,
            room.RoomType,
            room.Address,
            room.Ward,
            room.DistanceToCampusKm,
            room.ThumbnailUrl,
            room.IsVerified,
            room.Status,
            IsAvailable: string.Equals(room.Status, Constants.ListingStatuses.Available, StringComparison.OrdinalIgnoreCase),
            room.UpdatedAt);
    }
}
