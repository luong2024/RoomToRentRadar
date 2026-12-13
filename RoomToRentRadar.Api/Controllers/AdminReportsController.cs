using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin listing-report moderation queue endpoints (US12, UC-42, BR-RPT-04..05,
/// <c>operationId: listReports</c> and <c>resolveReport</c>).
/// </summary>
[ApiController]
[Route("api/admin/reports")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminReportsController : ControllerBase
{
    private readonly IListReportsUseCase _listReportsUseCase;
    private readonly IResolveReportUseCase _resolveReportUseCase;

    public AdminReportsController(
        IListReportsUseCase listReportsUseCase,
        IResolveReportUseCase resolveReportUseCase)
    {
        ArgumentNullException.ThrowIfNull(listReportsUseCase);
        ArgumentNullException.ThrowIfNull(resolveReportUseCase);

        _listReportsUseCase = listReportsUseCase;
        _resolveReportUseCase = resolveReportUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ReportDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<ReportDto>>> ListReports(
        [FromQuery] string? status = null,
        [FromQuery] string? targetType = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        // Preserve explicit empty ?status= / ?targetType= so the use case rejects them as 400 VALIDATION_FAILED.
        var rawStatus = status ?? (HttpContext?.Request.Query.ContainsKey("status") == true
            ? string.Empty
            : null);

        var rawTargetType = targetType ?? (HttpContext?.Request.Query.ContainsKey("targetType") == true
            ? string.Empty
            : null);

        var result = await _listReportsUseCase.ExecuteAsync(
            new ListReportsQuery(rawStatus, pageNumber, pageSize, rawTargetType),
            ct);
        return Ok(result);
    }

    [HttpPost("{reportId}/resolve")]
    [ProducesResponseType(typeof(ReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReportDto>> ResolveReport(
        [FromRoute] string reportId,
        [FromBody] ResolveReportRequest request,
        CancellationToken ct = default)
    {
        var command = new ResolveReportCommand(
            AdminUserId: User.GetRequiredUserId(),
            ReportId: reportId,
            Request: request);

        var result = await _resolveReportUseCase.ExecuteAsync(command, ct);
        return Ok(result);
    }
}
