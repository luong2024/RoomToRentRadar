using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin reference campus master-data management (US21 AC2, BR-ADM-06, ADR-012).
/// Every action enforces <see cref="AuthorizationPolicies.AdminPolicy"/>, and mutations require a strong
/// <c>If-Match</c> header.
/// </summary>
[ApiController]
[Route("api/admin/campuses")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminCampusesController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListAdminCampusesUseCase _listAdminCampusesUseCase;
    private readonly IGetAdminCampusUseCase _getAdminCampusUseCase;
    private readonly IUpdateAdminCampusUseCase _updateAdminCampusUseCase;

    public AdminCampusesController(
        IListAdminCampusesUseCase listAdminCampusesUseCase,
        IGetAdminCampusUseCase getAdminCampusUseCase,
        IUpdateAdminCampusUseCase updateAdminCampusUseCase)
    {
        ArgumentNullException.ThrowIfNull(listAdminCampusesUseCase);
        ArgumentNullException.ThrowIfNull(getAdminCampusUseCase);
        ArgumentNullException.ThrowIfNull(updateAdminCampusUseCase);

        _listAdminCampusesUseCase = listAdminCampusesUseCase;
        _getAdminCampusUseCase = getAdminCampusUseCase;
        _updateAdminCampusUseCase = updateAdminCampusUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<AdminCampusDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AdminCampusDto>>> ListCampuses(CancellationToken ct = default)
    {
        var campuses = await _listAdminCampusesUseCase.ExecuteAsync(ct);
        return Ok(campuses);
    }

    [HttpGet("{campusId}")]
    [ProducesResponseType(typeof(AdminCampusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminCampusDto>> GetCampus(
        [FromRoute] string campusId,
        CancellationToken ct = default)
    {
        var campus = await _getAdminCampusUseCase.ExecuteAsync(campusId, ct);
        EtagHelper.SetConcurrencyEtag(Response, campus.Version);
        return Ok(campus);
    }

    [HttpPut("{campusId}")]
    [ProducesResponseType(typeof(AdminCampusDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    public async Task<ActionResult<AdminCampusDto>> UpdateCampus(
        [FromRoute] string campusId,
        [FromBody] UpdateAdminCampusRequest request,
        CancellationToken ct = default)
    {
        var command = new UpdateAdminCampusCommand(
            AdminUserId: User.GetRequiredUserId(),
            CampusId: campusId,
            IfMatch: GetIfMatchHeader(),
            Request: request);

        var updated = await _updateAdminCampusUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, updated.Version);
        return Ok(updated);
    }

    private string? GetIfMatchHeader() =>
        Request.Headers.TryGetValue(IfMatchHeaderName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
