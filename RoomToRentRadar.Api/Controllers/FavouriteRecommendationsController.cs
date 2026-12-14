using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Recommendations;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US13 / T13.2 — "Một số phòng trọ có thể bạn sẽ quan tâm" trên màn hình Đã lưu.</summary>
[ApiController]
[Route("api/v1/favourites/recommendations")]
[Produces("application/json")]
public sealed class FavouriteRecommendationsController(
    IFavouriteRecommendationService recommendationService) : ControllerBase
{
    /// <summary>
    /// Trả 2–4 phòng đã xác minh, còn trống, khớp khoảng giá/khoảng cách của các phòng người dùng đã lưu
    /// (không gồm phòng đã lưu). Chưa lưu phòng nào thì trả các phòng gần trường nhất.
    /// </summary>
    /// <param name="limit">Số phòng muốn lấy, được đưa về khoảng 2–4 (mặc định 4).</param>
    /// <param name="campusId">Campus cần gợi ý; bỏ trống = campus xuất hiện nhiều nhất trong danh sách đã lưu.</param>
    /// <param name="cancellationToken">Hủy yêu cầu khi client ngắt kết nối.</param>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(FavouriteRecommendationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<FavouriteRecommendationsResponse>> Get(
        [FromQuery] int? limit = null,
        [FromQuery] string? campusId = null,
        CancellationToken cancellationToken = default)
    {
        if (!ControllerIdentityHelper.TryResolveUserId(this, out var userId, out var authError))
        {
            return authError!;
        }

        return Ok(await recommendationService.GetRecommendationsAsync(userId, limit, campusId, cancellationToken));
    }
}
