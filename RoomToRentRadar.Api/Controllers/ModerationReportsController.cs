using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Reports;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US12 / T12.1 — hàng đợi báo cáo cho Moderator/Admin.</summary>
[ApiController]
[Route("api/v1/moderation/reports")]
[Produces("application/json")]
public sealed class ModerationReportsController(IListingReportService reportService) : ControllerBase
{
    /// <summary>GET /api/v1/moderation/reports?status=Open&amp;reason=WrongPrice</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ListingReportQueueResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ListingReportQueueResponse>> GetQueue(
        [FromQuery] string? status,
        [FromQuery] string? reason,
        CancellationToken cancellationToken)
    {
        if (!ControllerIdentityHelper.TryResolveModerator(this, out _, out var authError))
        {
            return authError!;
        }

        return Ok(await reportService.GetQueueAsync(status, reason, cancellationToken));
    }

    /// <summary>PUT /api/v1/moderation/reports/{listingId}/{reportId} — body { "status": "Resolved|Dismissed", "note": "..." }.</summary>
    [HttpPut("{listingId}/{reportId}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ListingReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ListingReportDto>> Resolve(
        string listingId,
        string reportId,
        [FromBody] ResolveListingReportRequest request,
        CancellationToken cancellationToken)
    {
        if (!ControllerIdentityHelper.TryResolveModerator(this, out var moderatorId, out var authError))
        {
            return authError!;
        }

        try
        {
            var resolved = await reportService.ResolveAsync(listingId, reportId, moderatorId, request, cancellationToken);
            return resolved is null
                ? Problem(
                    title: "Không tìm thấy báo cáo",
                    detail: $"Không tìm thấy báo cáo '{reportId}' của tin '{listingId}'.",
                    statusCode: StatusCodes.Status404NotFound)
                : Ok(resolved);
        }
        catch (ListingReportConflictException ex)
        {
            return Problem(title: "Báo cáo đã được xử lý", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
