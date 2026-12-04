using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Listings;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin listing moderation (UC-41, BR-LST-04..08, ADR-011/012). Every action inherits
/// <see cref="AuthorizationPolicies.AdminPolicy"/>, and every mutation requires a strong
/// <c>If-Match</c> header. The controller only forwards input to the use cases: no business logic.
/// </summary>
[ApiController]
[Route("api/admin/rooms")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminRoomsController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListModerationRoomsUseCase _listModerationRoomsUseCase;
    private readonly IGetModerationRoomUseCase _getModerationRoomUseCase;
    private readonly IApproveListingUseCase _approveListingUseCase;
    private readonly IRejectListingUseCase _rejectListingUseCase;
    private readonly ISuspendListingUseCase _suspendListingUseCase;
    private readonly IAcknowledgeListingChangesUseCase _acknowledgeListingChangesUseCase;

    public AdminRoomsController(
        IListModerationRoomsUseCase listModerationRoomsUseCase,
        IGetModerationRoomUseCase getModerationRoomUseCase,
        IApproveListingUseCase approveListingUseCase,
        IRejectListingUseCase rejectListingUseCase,
        ISuspendListingUseCase suspendListingUseCase,
        IAcknowledgeListingChangesUseCase acknowledgeListingChangesUseCase)
    {
        ArgumentNullException.ThrowIfNull(listModerationRoomsUseCase);
        ArgumentNullException.ThrowIfNull(getModerationRoomUseCase);
        ArgumentNullException.ThrowIfNull(approveListingUseCase);
        ArgumentNullException.ThrowIfNull(rejectListingUseCase);
        ArgumentNullException.ThrowIfNull(suspendListingUseCase);
        ArgumentNullException.ThrowIfNull(acknowledgeListingChangesUseCase);

        _listModerationRoomsUseCase = listModerationRoomsUseCase;
        _getModerationRoomUseCase = getModerationRoomUseCase;
        _approveListingUseCase = approveListingUseCase;
        _rejectListingUseCase = rejectListingUseCase;
        _suspendListingUseCase = suspendListingUseCase;
        _acknowledgeListingChangesUseCase = acknowledgeListingChangesUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ModerationRoomSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<ModerationRoomSummaryDto>>> ListModerationRooms(
        [FromQuery] string? queue,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _listModerationRoomsUseCase.ExecuteAsync(
            new ListModerationRoomsQuery(queue, pageNumber, pageSize), ct);
        return Ok(result);
    }

    [HttpGet("{roomId}")]
    [ProducesResponseType(typeof(ModerationRoomDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ModerationRoomDto>> GetModerationRoom(
        [FromRoute] string roomId,
        CancellationToken ct)
    {
        var result = await _getModerationRoomUseCase.ExecuteAsync(roomId, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{roomId}/approve")]
    [ProducesResponseType(typeof(MyListingDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<MyListingDetailDto>> ApproveListing(
        [FromRoute] string roomId,
        [FromBody] ApproveListingRequest request,
        CancellationToken ct)
    {
        var command = new ApproveListingCommand(
            AdminUserId: User.GetRequiredUserId(),
            RoomId: roomId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _approveListingUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{roomId}/reject")]
    [ProducesResponseType(typeof(MyListingDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<MyListingDetailDto>> RejectListing(
        [FromRoute] string roomId,
        [FromBody] ReasonRequest request,
        CancellationToken ct)
    {
        var command = new RejectListingCommand(
            AdminUserId: User.GetRequiredUserId(),
            RoomId: roomId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _rejectListingUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{roomId}/suspend")]
    [ProducesResponseType(typeof(MyListingDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<MyListingDetailDto>> SuspendListing(
        [FromRoute] string roomId,
        [FromBody] ReasonRequest request,
        CancellationToken ct)
    {
        var command = new SuspendListingCommand(
            AdminUserId: User.GetRequiredUserId(),
            RoomId: roomId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _suspendListingUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{roomId}/acknowledge-changes")]
    [ProducesResponseType(typeof(MyListingDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<MyListingDetailDto>> AcknowledgeListingChanges(
        [FromRoute] string roomId,
        CancellationToken ct)
    {
        var command = new AcknowledgeListingChangesCommand(
            AdminUserId: User.GetRequiredUserId(),
            RoomId: roomId,
            IfMatch: GetIfMatchHeader());

        var result = await _acknowledgeListingChangesUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    private string? GetIfMatchHeader() =>
        Request.Headers.TryGetValue(IfMatchHeaderName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
