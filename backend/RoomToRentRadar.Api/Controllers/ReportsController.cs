using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Abstractions.Reports;
using RoomToRentRadar.Api.Models;
using ListingReport = RoomToRentRadar.Models.ListingReport;

namespace RoomToRentRadar.Api.Controllers
{
    /// <summary>
    /// US13 / T13.1 — MVC Controller for submitting listing reports and viewing the Admin moderation queue.
    /// </summary>
    [ApiController]
    [Route("api/reports")]
    [Produces("application/json")]
    public sealed class ReportsController : ControllerBase
    {
        private readonly IListingReportRepository _reports;
        private readonly ILogger<ReportsController> _logger;

        public ReportsController(IListingReportRepository reports, ILogger<ReportsController> logger)
        {
            _reports = reports;
            _logger = logger;
        }

        /// <summary>
        /// POST /api/reports → 201 Created (US13 AC2 &amp; AC3: queues report with Status = Pending).
        /// </summary>
        [HttpPost]
        [Authorize]
        [ProducesResponseType<ReportResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<ErrorResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Submit(SubmitReportRequest request)
        {
            if (!AuthController.TryGetUserId(User, out var reporterUserId))
            {
                return Unauthorized(new ErrorResponse("Token không hợp lệ."));
            }

            var report = new ListingReport
            {
                RoomId = request.RoomId,
                ReporterUserId = reporterUserId,
                Reason = request.Reason.Trim(),
                Note = request.Note?.Trim() ?? string.Empty,
                Status = Constants.ReportStatuses.Pending
            };

            var id = await _reports.SubmitReportAsync(report);
            _logger.LogInformation("User {UserId} reported listing {RoomId} (ReportId={ReportId}).",
                reporterUserId, request.RoomId, id);

            return Created($"/api/reports/{id}", ToResponse(report));
        }

        /// <summary>
        /// GET /api/reports/pending → 200 OK list of pending reports for ICTU Admin moderation queue (US13 AC3).
        /// </summary>
        [HttpGet("pending")]
        [Authorize(Roles = Constants.UserRoles.Admin)]
        [ProducesResponseType<List<ReportResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> ListPending()
        {
            var pending = await _reports.ListPendingReportsAsync();
            return Ok(pending.Select(ToResponse).ToList());
        }

        private static ReportResponse ToResponse(ListingReport report) =>
            new(report.Id, report.RoomId, report.ReporterUserId, report.Reason, report.Note, report.Status, report.CreatedAt);
    }
}
