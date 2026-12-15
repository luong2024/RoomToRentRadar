using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadar.Api.Controllers;

[ApiController]
[Route("api/admin/reports")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminReportsController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListReportsUseCase _listReportsUseCase;
    private readonly IGetReportDetailUseCase _getReportDetailUseCase;
    private readonly IResolveReportUseCase _resolveReportUseCase;

    public AdminReportsController(
        IListReportsUseCase listReportsUseCase,
        IGetReportDetailUseCase getReportDetailUseCase,
        IResolveReportUseCase resolveReportUseCase)
    {
        ArgumentNullException.ThrowIfNull(listReportsUseCase);
        ArgumentNullException.ThrowIfNull(getReportDetailUseCase);
        ArgumentNullException.ThrowIfNull(resolveReportUseCase);

        _listReportsUseCase = listReportsUseCase;
        _getReportDetailUseCase = getReportDetailUseCase;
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
        [FromQuery] string? reason = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var rawStatus = status ?? (HttpContext?.Request.Query.ContainsKey("status") == true
            ? string.Empty
            : null);

        var rawTargetType = targetType ?? (HttpContext?.Request.Query.ContainsKey("targetType") == true
            ? string.Empty
            : null);

        var rawReason = reason ?? (HttpContext?.Request.Query.ContainsKey("reason") == true
            ? string.Empty
            : null);

        var result = await _listReportsUseCase.ExecuteAsync(
            new ListReportsQuery(rawStatus, pageNumber, pageSize, rawTargetType, rawReason),
            ct);
        return Ok(result);
    }

    [HttpGet("{reportId}")]
    [ProducesResponseType(typeof(ReportDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReportDetailDto>> GetReportDetail(
        [FromRoute] string reportId,
        CancellationToken ct = default)
    {
        var result = await _getReportDetailUseCase.ExecuteAsync(reportId, ct);
        if (Response is not null)
        {
            EtagHelper.SetConcurrencyEtag(Response, result.Version);
        }

        return Ok(result);
    }

    [HttpPost("{reportId}/resolve")]
    [ProducesResponseType(typeof(ReportDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<ReportDto>> ResolveReport(
        [FromRoute] string reportId,
        [FromBody] ResolveReportRequest request,
        CancellationToken ct = default)
    {
        var command = new ResolveReportCommand(
            AdminUserId: User.GetRequiredUserId(),
            ReportId: reportId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _resolveReportUseCase.ExecuteAsync(command, ct);
        if (Response is not null)
        {
            EtagHelper.SetConcurrencyEtag(Response, result.Version);
        }

        return Ok(result);
    }

    private string? GetIfMatchHeader() =>
        HttpContext?.Request.Headers.TryGetValue(IfMatchHeaderName, out var values) == true && values.Count > 0
            ? values[0]
            : null;
}
