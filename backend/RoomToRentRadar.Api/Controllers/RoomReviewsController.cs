using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Rooms;
using RoomToRentRadar.Api.Models;
using RoomToRentRadar.Infrastructure.Reviews;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/rooms/reviews")]
public sealed class RoomReviewsController(
    IRoomListingRepository rooms, IRoomReviewRepository reviews) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoomReviewSummary>>> GetSummaries(
        [FromQuery] int[] roomId, CancellationToken cancellationToken)
    {
        if (roomId.Length is < 1 or > 100 || roomId.Any(id => id <= 0))
            return BadRequest(new ErrorResponse("Cần từ 1 đến 100 mã phòng hợp lệ."));

        return Ok(await reviews.GetSummariesAsync(roomId.Distinct().ToArray(), cancellationToken));
    }

    [HttpGet("{roomId:int}/latest")]
    public async Task<ActionResult<RoomReviewComment>> GetLatest(int roomId, CancellationToken cancellationToken)
    {
        var room = await rooms.GetByIdAsync(roomId);
        if (room is null || !room.IsVerified) return NotFound();

        var comment = await reviews.GetLatestCommentAsync(roomId, cancellationToken);
        return comment is null ? NoContent() : Ok(comment);
    }

    [Authorize(Roles = Constants.UserRoles.Student)]
    [HttpPut("{roomId:int}")]
    public async Task<ActionResult<RoomReviewSummary>> Save(
        int roomId, SaveRoomReviewRequest request, CancellationToken cancellationToken)
    {
        if (!AuthController.TryGetUserId(User, out var userId))
            return Unauthorized(new ErrorResponse("Token không hợp lệ."));

        if (!request.ConfirmStayed)
            return BadRequest(new ErrorResponse("Chỉ gửi đánh giá nếu bạn từng thuê và ở tại phòng này."));

        var room = await rooms.GetByIdAsync(roomId);
        if (room is null || !room.IsVerified)
            return NotFound(new ErrorResponse("Không tìm thấy phòng trọ đã xác thực."));
        if (room.LandlordId == userId)
            return BadRequest(new ErrorResponse("Bạn không thể đánh giá phòng của mình."));

        return Ok(await reviews.SaveAsync(roomId, userId, request.Stars, cancellationToken, request.Comment?.Trim()));
    }
}
