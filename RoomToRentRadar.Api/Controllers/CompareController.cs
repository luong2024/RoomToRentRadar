using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Compare;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US14 / T14.1 — so sánh 2 phòng (A vs B) với điểm 3 trục và tóm tắt AI. Khách (Guest) cũng dùng được.</summary>
[ApiController]
[Route("api/v1/compare")]
[Produces("application/json")]
public sealed class CompareController(IRoomComparisonService comparisonService) : ControllerBase
{
    /// <summary>
    /// Chấm điểm /10 cho chi phí, khoảng cách tới ICTU, không gian &amp; tiện ích; trả phòng nên chọn và đoạn
    /// "Tóm tắt &amp; Đánh giá AI". Nút "Phân tích lại" trên app gọi lại endpoint này.
    /// </summary>
    /// <param name="request">Id của Phòng A và Phòng B (phải khác nhau, đã được duyệt).</param>
    /// <param name="cancellationToken">Hủy yêu cầu khi client ngắt kết nối.</param>
    [HttpPost("ai-summary")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CompareAiSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CompareAiSummaryResponse>> AiSummary(
        [FromBody] CompareAiSummaryRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await comparisonService.CompareAsync(request, cancellationToken));
        }
        catch (CompareRoomNotFoundException ex)
        {
            return Problem(detail: ex.Message, statusCode: StatusCodes.Status404NotFound, title: "Không tìm thấy phòng");
        }
    }
}
