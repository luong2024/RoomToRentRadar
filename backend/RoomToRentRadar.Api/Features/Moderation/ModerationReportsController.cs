using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Api.Features.Auth;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Moderation;
using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Moderation;
using RoomToRentRadar.UseCases.Moderation;

namespace RoomToRentRadar.Api.Features.Moderation;

[ApiController]
[Authorize(Policy = AuthPolicies.ModeratorOrAdmin)]
[Route("api/v1/moderation/reports")]
public sealed class ModerationReportsController(
    IModerationQueueUseCase moderationQueueUseCase,
    IModerationActionsUseCase moderationActionsUseCase) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(ModerationReportQueueDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<ModerationReportQueueDto>> GetQueue(
        [FromQuery] ModerationQueueParameters parameters,
        CancellationToken cancellationToken)
    {
        if (!ModerationQueueQueryValidator.TryCreate(parameters, out var query, out var problem))
        {
            return this.ToProblemResult(problem!);
        }

        ModerationQueueCursor? cursor = null;
        if (query.Cursor is not null)
        {
            if (!ModerationQueueCursorCodec.TryDecode(query.Cursor, out var decoded))
            {
                return this.ToProblemResult(ModerationProblemFactory.InvalidQuery(
                    ModerationProblemFactory.InvalidCursor,
                    "cursor is not a valid moderation queue cursor."));
            }

            cursor = decoded;
        }

        var queue = await moderationQueueUseCase.GetQueueAsync(query, cursor, cancellationToken);
        return Ok(queue);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ModerationReportDetailDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<ModerationReportDetailDto>> GetReport(
        Guid id,
        CancellationToken cancellationToken)
    {
        var report = await moderationQueueUseCase.GetReportAsync(id, cancellationToken);
        return report is null
            ? this.ToProblemResult(ModerationProblemFactory.ReportNotFoundProblem())
            : Ok(report);
    }

    [HttpPost("{id:guid}/claim")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> ClaimReport(
        Guid id,
        CancellationToken cancellationToken)
    {
        var outcome = await moderationActionsUseCase.ClaimAsync(id, CurrentUserId, cancellationToken);
        return outcome switch
        {
            ModerationActionOutcome.Success => NoContent(),
            ModerationActionOutcome.ReportNotFound => this.ToProblemResult(ModerationProblemFactory.ReportNotFoundProblem()),
            _ => this.ToProblemResult(ModerationProblemFactory.ClaimConflictProblem(
                "The report group is already claimed by another moderator."))
        };
    }

    [HttpDelete("{id:guid}/claim")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> ReleaseReport(
        Guid id,
        CancellationToken cancellationToken)
    {
        var outcome = await moderationActionsUseCase.ReleaseAsync(
            id, CurrentUserId, IsAdmin, cancellationToken);
        return outcome switch
        {
            ModerationActionOutcome.Success => NoContent(),
            ModerationActionOutcome.ReportNotFound => this.ToProblemResult(ModerationProblemFactory.ReportNotFoundProblem()),
            ModerationActionOutcome.NotClaimOwner => this.ToProblemResult(ModerationProblemFactory.NotClaimOwnerProblem()),
            _ => this.ToProblemResult(ModerationProblemFactory.ClaimConflictProblem(
                "The report group is not currently claimed or the claim has expired."))
        };
    }

    [HttpPost("{id:guid}/resolve")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<IActionResult> ResolveReport(
        Guid id,
        [FromBody] ResolveModerationReportRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModerationResolutionActionWire.TryParse(request.Action?.Trim(), out var action))
        {
            return this.ToProblemResult(ModerationProblemFactory.InvalidResolutionActionProblem());
        }

        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            return this.ToProblemResult(ModerationProblemFactory.InvalidNoteProblem("note is required."));
        }

        if (note.Length > ModerationReportLimits.MaximumNoteLength)
        {
            return this.ToProblemResult(ModerationProblemFactory.InvalidNoteProblem(
                $"note must contain at most {ModerationReportLimits.MaximumNoteLength} characters."));
        }

        var outcome = await moderationActionsUseCase.ResolveAsync(
            id, CurrentUserId, IsAdmin, action, note, cancellationToken);
        return outcome switch
        {
            ModerationActionOutcome.Success => NoContent(),
            ModerationActionOutcome.ReportNotFound => this.ToProblemResult(ModerationProblemFactory.ReportNotFoundProblem()),
            ModerationActionOutcome.NotClaimOwner => this.ToProblemResult(ModerationProblemFactory.NotClaimOwnerProblem()),
            ModerationActionOutcome.ClaimConflict => this.ToProblemResult(ModerationProblemFactory.ClaimConflictProblem(
                "Claim the report group before resolving it.")),
            ModerationActionOutcome.InvalidReportState => this.ToProblemResult(ModerationProblemFactory.InvalidReportStateProblem(
                "The report group has no open or in-review reports.")),
            ModerationActionOutcome.InvalidListingTransition =>
                this.ToProblemResult(ModerationProblemFactory.InvalidListingTransitionProblem()),
            _ => this.ToProblemResult(ModerationProblemFactory.ResolutionConflictProblem())
        };
    }

    private Guid CurrentUserId => User.GetUserId();

    private bool IsAdmin
        => User.IsInRole(UserRoleWire.Admin);
}
