using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Requests.Reviews;
using RoomToRentRadar.Ports.Contracts.Responses.Reviews;
using RoomToRentRadar.Ports.Inbound.UseCases.Reviews;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Room rating and review endpoints (US16 AC1, AC2, AC4).
/// </summary>
[ApiController]
[Route("api/rooms/{roomId}/reviews")]
public sealed class RoomReviewsController : ControllerBase
{
    private readonly IListRoomReviewsUseCase _listRoomReviewsUseCase;
    private readonly ICreateRoomReviewUseCase _createRoomReviewUseCase;
    private readonly IUpdateRoomReviewUseCase _updateRoomReviewUseCase;
    private readonly IDeleteRoomReviewUseCase _deleteRoomReviewUseCase;

    public RoomReviewsController(
        IListRoomReviewsUseCase listRoomReviewsUseCase,
        ICreateRoomReviewUseCase createRoomReviewUseCase,
        IUpdateRoomReviewUseCase updateRoomReviewUseCase,
        IDeleteRoomReviewUseCase deleteRoomReviewUseCase)
    {
        _listRoomReviewsUseCase = listRoomReviewsUseCase ?? throw new ArgumentNullException(nameof(listRoomReviewsUseCase));
        _createRoomReviewUseCase = createRoomReviewUseCase ?? throw new ArgumentNullException(nameof(createRoomReviewUseCase));
        _updateRoomReviewUseCase = updateRoomReviewUseCase ?? throw new ArgumentNullException(nameof(updateRoomReviewUseCase));
        _deleteRoomReviewUseCase = deleteRoomReviewUseCase ?? throw new ArgumentNullException(nameof(deleteRoomReviewUseCase));
    }

    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RoomReviewsPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RoomReviewsPageDto>> ListReviews(
        string roomId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        var result = await _listRoomReviewsUseCase
            .ExecuteAsync(new ListRoomReviewsQuery(roomId, pageNumber, pageSize), ct);
        return Ok(result);
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
    [ProducesResponseType(typeof(RoomReviewDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RoomReviewDto>> CreateReview(
        string roomId,
        [FromBody] CreateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        var studentId = User.GetRequiredUserId();
        var result = await _createRoomReviewUseCase.ExecuteAsync(roomId, studentId, request, ct);

        if (Response is not null && long.TryParse(result.ConcurrencyToken, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            EtagHelper.SetConcurrencyEtag(Response, version);
        }

        return CreatedAtAction(nameof(ListReviews), new { roomId }, result);
    }

    [HttpPut("{reviewId}")]
    [Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
    [ProducesResponseType(typeof(RoomReviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<RoomReviewDto>> UpdateReview(
        string roomId,
        string reviewId,
        [FromBody] UpdateRoomReviewRequest request,
        CancellationToken ct = default)
    {
        var studentId = User.GetRequiredUserId();
        var ifMatch = Request?.Headers.IfMatch.ToString();
        var result = await _updateRoomReviewUseCase.ExecuteAsync(roomId, reviewId, studentId, ifMatch, request, ct);

        if (Response is not null && long.TryParse(result.ConcurrencyToken, NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            EtagHelper.SetConcurrencyEtag(Response, version);
        }

        return Ok(result);
    }

    [HttpDelete("{reviewId}")]
    [Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteReview(
        string roomId,
        string reviewId,
        CancellationToken ct = default)
    {
        var studentId = User.GetRequiredUserId();
        await _deleteRoomReviewUseCase.ExecuteAsync(roomId, reviewId, studentId, ct);
        return NoContent();
    }
}
