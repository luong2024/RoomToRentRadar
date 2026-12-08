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
/// Admin user account management (UC-45, BR-ADM-02..04, ADR-012).
/// Every action enforces <see cref="AuthorizationPolicies.AdminPolicy"/>, and every mutation requires a strong
/// <c>If-Match</c> header.
/// </summary>
[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminUsersController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListAdminUsersUseCase _listAdminUsersUseCase;
    private readonly IGetAdminUserUseCase _getAdminUserUseCase;
    private readonly ILockUserUseCase _lockUserUseCase;
    private readonly IUnlockUserUseCase _unlockUserUseCase;

    public AdminUsersController(
        IListAdminUsersUseCase listAdminUsersUseCase,
        IGetAdminUserUseCase getAdminUserUseCase,
        ILockUserUseCase lockUserUseCase,
        IUnlockUserUseCase unlockUserUseCase)
    {
        ArgumentNullException.ThrowIfNull(listAdminUsersUseCase);
        ArgumentNullException.ThrowIfNull(getAdminUserUseCase);
        ArgumentNullException.ThrowIfNull(lockUserUseCase);
        ArgumentNullException.ThrowIfNull(unlockUserUseCase);

        _listAdminUsersUseCase = listAdminUsersUseCase;
        _getAdminUserUseCase = getAdminUserUseCase;
        _lockUserUseCase = lockUserUseCase;
        _unlockUserUseCase = unlockUserUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdminUserSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AdminUserSummaryDto>>> ListUsers(
        [FromQuery] string? search = null,
        [FromQuery] string? role = null,
        [FromQuery] string? status = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _listAdminUsersUseCase.ExecuteAsync(
            new ListAdminUsersQuery(search, role, status, pageNumber, pageSize), ct);
        return Ok(result);
    }

    [HttpGet("{userId}")]
    [ProducesResponseType(typeof(AdminUserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminUserDetailDto>> GetUser(
        [FromRoute] string userId,
        CancellationToken ct)
    {
        var result = await _getAdminUserUseCase.ExecuteAsync(userId, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{userId}/lock")]
    [ProducesResponseType(typeof(AdminUserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<AdminUserDetailDto>> LockUser(
        [FromRoute] string userId,
        [FromBody] ReasonRequest request,
        CancellationToken ct)
    {
        var command = new LockUserCommand(
            AdminUserId: User.GetRequiredUserId(),
            TargetUserId: userId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var result = await _lockUserUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    [HttpPost("{userId}/unlock")]
    [ProducesResponseType(typeof(AdminUserDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<AdminUserDetailDto>> UnlockUser(
        [FromRoute] string userId,
        CancellationToken ct)
    {
        var command = new UnlockUserCommand(
            AdminUserId: User.GetRequiredUserId(),
            TargetUserId: userId,
            IfMatch: GetIfMatchHeader());

        var result = await _unlockUserUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result);
    }

    private string? GetIfMatchHeader() =>
        Request.Headers.TryGetValue(IfMatchHeaderName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
