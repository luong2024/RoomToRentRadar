using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Listing report submission endpoint (US12, UC-15, BR-RPT-01..03, <c>operationId: reportRoom</c>).
/// Any signed-in user may report a publicly viewable listing they do not own.
/// </summary>
[ApiController]
[Authorize]
[Route("api/rooms/{roomId}/reports")]
public sealed class RoomReportsController : ControllerBase
{
    private readonly IReportRoomUseCase _reportRoomUseCase;

    public RoomReportsController(IReportRoomUseCase reportRoomUseCase)
    {
        ArgumentNullException.ThrowIfNull(reportRoomUseCase);
        _reportRoomUseCase = reportRoomUseCase;
    }

    [HttpPost]
    [ProducesResponseType(typeof(ReportCreatedDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ReportCreatedDto>> ReportRoom(
        [FromRoute] string roomId,
        [FromBody] CreateReportRequest request,
        CancellationToken ct = default)
    {
        var command = new ReportRoomCommand(
            ReporterUserId: User.GetRequiredUserId(),
            RoomId: roomId,
            Request: request);

        var result = await _reportRoomUseCase.ExecuteAsync(command, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}
