using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin landlord verification (UC-40, BR-ADM-01, BR-ADM-04, ADR-012).
/// Every action enforces <see cref="AuthorizationPolicies.AdminPolicy"/>, and every mutation requires a strong
/// <c>If-Match</c> header.
/// </summary>
[ApiController]
[Route("api/admin/landlords")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminLandlordsController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListPendingLandlordsUseCase _listPendingLandlordsUseCase;
    private readonly IApproveLandlordAdminUseCase _approveLandlordAdminUseCase;
    private readonly IRejectLandlordUseCase _rejectLandlordUseCase;

    public AdminLandlordsController(
        IListPendingLandlordsUseCase listPendingLandlordsUseCase,
        IApproveLandlordAdminUseCase approveLandlordAdminUseCase,
        IRejectLandlordUseCase rejectLandlordUseCase)
    {
        ArgumentNullException.ThrowIfNull(listPendingLandlordsUseCase);
        ArgumentNullException.ThrowIfNull(approveLandlordAdminUseCase);
        ArgumentNullException.ThrowIfNull(rejectLandlordUseCase);

        _listPendingLandlordsUseCase = listPendingLandlordsUseCase;
        _approveLandlordAdminUseCase = approveLandlordAdminUseCase;
        _rejectLandlordUseCase = rejectLandlordUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PendingLandlordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<PendingLandlordDto>>> ListPendingLandlords(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _listPendingLandlordsUseCase.ExecuteAsync(
            new ListPendingLandlordsQuery(pageNumber, pageSize), ct);
        return Ok(result);
    }

    [HttpPost("{userId}/approve")]
    [ProducesResponseType(typeof(AdminUserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<AdminUserDetailDto>> ApproveLandlord(
        [FromRoute] string userId,
        CancellationToken ct)
    {
        var command = new ApproveLandlordAdminCommand(
            AdminUserId: User.GetRequiredUserId(),
            LandlordUserId: userId,
            IfMatch: GetIfMatchHeader());

        var result = await _approveLandlordAdminUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{userId}/reject")]
    [ProducesResponseType(typeof(AdminUserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<AdminUserDetailDto>> RejectLandlord(
        [FromRoute] string userId,
        [FromBody] ReasonRequest request,
        CancellationToken ct)
    {
        var command = new RejectLandlordCommand(
            AdminUserId: User.GetRequiredUserId(),
            LandlordUserId: userId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _rejectLandlordUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    private string? GetIfMatchHeader() =>
        Request.Headers.TryGetValue(IfMatchHeaderName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
