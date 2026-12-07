using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Admin;
using RoomToRentRadar.Ports.Contracts.Responses.Admin;
using RoomToRentRadar.Ports.Inbound.UseCases.Admin;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin landlord verification (UC-40, BR-AUTH-03). Inherits
/// <see cref="AuthorizationPolicies.AdminPolicy"/>; the controller only forwards input to the use case.
/// </summary>
[ApiController]
[Route("api/admin/landlords")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
public sealed class AdminLandlordsController : ControllerBase
{
    private readonly IListPendingLandlordsUseCase _listPendingLandlordsUseCase;

    public AdminLandlordsController(IListPendingLandlordsUseCase listPendingLandlordsUseCase)
    {
        ArgumentNullException.ThrowIfNull(listPendingLandlordsUseCase);
        _listPendingLandlordsUseCase = listPendingLandlordsUseCase;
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
}
