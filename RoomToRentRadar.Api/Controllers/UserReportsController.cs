using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.Reports;
using RoomToRentRadar.Ports.Contracts.Responses.Reports;
using RoomToRentRadar.Ports.Inbound.UseCases.Reports;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// User report submission endpoint (US18 AC1–AC2, UC-19, BR-RPT-01..03, BR-RPT-06,
/// <c>operationId: reportUser</c>). Any signed-in user may report an existing Student or Landlord
/// account other than themselves.
/// </summary>
[ApiController]
[Authorize]
[Route("api/users/{userId}/reports")]
public sealed class UserReportsController : ControllerBase
{
    private readonly IReportUserUseCase _reportUserUseCase;

    public UserReportsController(IReportUserUseCase reportUserUseCase)
    {
        ArgumentNullException.ThrowIfNull(reportUserUseCase);
        _reportUserUseCase = reportUserUseCase;
    }

    [HttpPost]
    [ProducesResponseType(typeof(ReportCreatedDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ReportCreatedDto>> ReportUser(
        [FromRoute] string userId,
        [FromBody] CreateReportRequest request,
        CancellationToken ct = default)
    {
        var command = new ReportUserCommand(
            ReporterUserId: User.GetRequiredUserId(),
            TargetUserId: userId,
            Request: request);

        var result = await _reportUserUseCase.ExecuteAsync(command, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}
