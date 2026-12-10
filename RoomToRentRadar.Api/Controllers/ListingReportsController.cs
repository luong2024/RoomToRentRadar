using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Reports;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US12 / T12.1 — người thuê báo cáo tin đăng sai sự thật (MAUI T12.2 <c>ReportListingBottomSheet</c>).</summary>
[ApiController]
[Route("api/v1/listings/{listingId}/reports")]
[Produces("application/json")]
public sealed class ListingReportsController(IListingReportService reportService) : ControllerBase
{
    /// <summary>POST /api/v1/listings/{listingId}/reports — body { "reason": "FakePhoto|WrongPrice|RentedOut", "note": "..." }.</summary>
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ListingReportCreatedResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ListingReportCreatedResponse>> Create(
        string listingId,
        [FromBody] CreateListingReportRequest request,
        CancellationToken cancellationToken)
    {
        // Cho phép báo cáo ẩn danh; chỉ định danh thật (không phải DevAuth fallback dùng chung) mới dùng để chặn báo cáo trùng.
        var reporterId = ControllerIdentityHelper.GetExplicitUserId(this)?.Trim() is { Length: <= 100 } id ? id : null;

        try
        {
            var created = await reportService.CreateAsync(listingId, reporterId, request, cancellationToken);
            return created is null
                ? Problem(
                    title: "Không tìm thấy phòng",
                    detail: $"Không tìm thấy tin đăng '{listingId}'.",
                    statusCode: StatusCodes.Status404NotFound)
                : Created($"/api/v1/moderation/reports/{created.ListingId}/{created.ReportId}", created);
        }
        catch (ListingReportConflictException ex)
        {
            return Problem(title: "Báo cáo trùng lặp", detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
        }
    }
}
