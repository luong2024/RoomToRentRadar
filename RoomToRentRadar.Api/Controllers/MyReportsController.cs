using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Ownership-scoped "My Reports" history endpoint (US18 AC3, UC-26, BR-RPT-07,
/// <c>operationId: listMyReports</c>).
/// </summary>
[ApiController]
[Authorize]
[Route("api/me/reports")]
public sealed class MyReportsController : ControllerBase
{
    private readonly IListMyReportsUseCase _listMyReportsUseCase;

    public MyReportsController(IListMyReportsUseCase listMyReportsUseCase)
    {
        ArgumentNullException.ThrowIfNull(listMyReportsUseCase);
        _listMyReportsUseCase = listMyReportsUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<MyReportDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<MyReportDto>>> ListMyReports(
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

        var query = new ListMyReportsQuery(
            ReporterUserId: User.GetRequiredUserId(),
            Status: rawStatus,
            TargetType: rawTargetType,
            PageNumber: pageNumber,
            PageSize: pageSize);

        var result = await _listMyReportsUseCase.ExecuteAsync(query, ct);
        return Ok(result);
    }
}
