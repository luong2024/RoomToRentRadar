using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/admin/rooms")]
[Authorize(Policy = AuthorizationPolicies.AdminOnly)]
[Produces("application/json")]
public sealed class AdminRoomModerationController : ControllerBase
{
    private readonly IGetPendingRoomListingsUseCase _getPendingUseCase;
    private readonly IApproveRoomListingUseCase _approveUseCase;
    private readonly IRejectRoomListingUseCase _rejectUseCase;
    private readonly IRemoveReportedListingUseCase? _removeUseCase;
    private readonly IGetAdminRoomDetailUseCase? _getDetailUseCase;
    private readonly ILogger<AdminRoomModerationController> _logger;

    public AdminRoomModerationController(
        IGetPendingRoomListingsUseCase getPendingUseCase,
        IApproveRoomListingUseCase approveUseCase,
        IRejectRoomListingUseCase rejectUseCase,
        ILogger<AdminRoomModerationController> logger,
        IRemoveReportedListingUseCase? removeUseCase = null,
        IGetAdminRoomDetailUseCase? getDetailUseCase = null)
    {
        _getPendingUseCase = getPendingUseCase ?? throw new ArgumentNullException(nameof(getPendingUseCase));
        _approveUseCase = approveUseCase ?? throw new ArgumentNullException(nameof(approveUseCase));
        _rejectUseCase = rejectUseCase ?? throw new ArgumentNullException(nameof(rejectUseCase));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _removeUseCase = removeUseCase;
        _getDetailUseCase = getDetailUseCase;
    }

    [HttpGet("pending")]
    [ProducesResponseType(typeof(PagedResult<PendingRoomModerationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetPendingRoomsAsync(
        [FromQuery] GetPendingRoomsRequest request,
        CancellationToken cancellationToken)
    {
        var query = (request ?? new GetPendingRoomsRequest()).ToQuery();
        var result = await _getPendingUseCase.ExecuteAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(AdminRoomDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoomDetailForAdminAsync(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        if (_getDetailUseCase is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Detail = "Admin room detail service is not configured.",
                Instance = HttpContext.Request.Path
            });
        }

        var result = await _getDetailUseCase.ExecuteAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id}/approve")]
    [ProducesResponseType(typeof(RoomModerationDecisionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApproveRoomAsync(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        if (!TryGetModeratorId(out var moderatorId))
        {
            return UnauthorizedProblem();
        }

        var result = await _approveUseCase.ExecuteAsync(
            new ApproveRoomModerationCommand(id, moderatorId),
            cancellationToken);

        _logger.LogInformation(
            "Room listing {RoomId} approved by moderator {ModeratorId}.",
            result.RoomId,
            moderatorId);

        return Ok(result);
    }

    [HttpPost("{id}/reject")]
    [ProducesResponseType(typeof(RoomModerationDecisionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RejectRoomAsync(
        [FromRoute] string id,
        [FromBody] RejectRoomModerationRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetModeratorId(out var moderatorId))
        {
            return UnauthorizedProblem();
        }

        if (request is null)
        {
            throw new RequestValidationException("reason", "Rejection reason is required.");
        }

        var result = await _rejectUseCase.ExecuteAsync(
            new RejectRoomModerationCommand(id, moderatorId, request.Reason),
            cancellationToken);

        _logger.LogInformation(
            "Room listing {RoomId} rejected by moderator {ModeratorId}.",
            result.RoomId,
            moderatorId);

        return Ok(result);
    }

    [HttpPost("{id}/remove")]
    [ProducesResponseType(typeof(RemoveReportedListingResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveRoomAsync(
        [FromRoute] string id,
        [FromBody] RemoveReportedListingRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetModeratorId(out var adminId))
        {
            return UnauthorizedProblem();
        }

        if (_removeUseCase is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "Service Unavailable",
                Detail = "Reported listing removal service is not configured.",
                Instance = HttpContext.Request.Path
            });
        }

        if (request is null)
        {
            throw new RequestValidationException("removalReason", "Removal reason is required.");
        }

        var result = await _removeUseCase.ExecuteAsync(
            new RemoveReportedListingCommand(
                id,
                adminId,
                request.RemovalReason,
                request.ReportId,
                request.ExpectedReportETag),
            cancellationToken);

        _logger.LogInformation(
            "Room listing {RoomId} removed by administrator {AdminId}; resolved {ResolvedReportsCount} open report(s).",
            result.RoomId,
            adminId,
            result.ResolvedReportsCount);

        return Ok(result);
    }

    private bool TryGetModeratorId(out Guid moderatorId)
    {
        moderatorId = Guid.Empty;
        var subClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;

        return !string.IsNullOrWhiteSpace(subClaim)
            && Guid.TryParse(subClaim, out moderatorId)
            && moderatorId != Guid.Empty;
    }

    private UnauthorizedObjectResult UnauthorizedProblem() =>
        Unauthorized(new ProblemDetails
        {
            Status = StatusCodes.Status401Unauthorized,
            Title = "Unauthorized",
            Detail = "A valid administrator identifier is missing from the security token.",
            Instance = HttpContext.Request.Path
        });
}
