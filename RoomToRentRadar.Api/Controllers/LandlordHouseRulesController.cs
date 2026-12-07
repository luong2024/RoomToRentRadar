using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.Landlord;
using RoomToRentRadar.Ports.Contracts.Requests.Listings;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Ports.Inbound.UseCases.Landlord;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Landlord versioned house-rules endpoints (US11 AC3, UC-34, BR-HR-01..02).
/// </summary>
[ApiController]
[Route("api/landlord/rooms/{roomId}/house-rules")]
[Authorize(Policy = AuthorizationPolicies.LandlordPolicy)]
public sealed class LandlordHouseRulesController : ControllerBase
{
    private readonly IUpdateHouseRulesUseCase _updateHouseRulesUseCase;
    private readonly IListHouseRulesVersionsUseCase _listHouseRulesVersionsUseCase;

    public LandlordHouseRulesController(
        IUpdateHouseRulesUseCase updateHouseRulesUseCase,
        IListHouseRulesVersionsUseCase listHouseRulesVersionsUseCase)
    {
        ArgumentNullException.ThrowIfNull(updateHouseRulesUseCase);
        ArgumentNullException.ThrowIfNull(listHouseRulesVersionsUseCase);

        _updateHouseRulesUseCase = updateHouseRulesUseCase;
        _listHouseRulesVersionsUseCase = listHouseRulesVersionsUseCase;
    }

    [HttpPut]
    [ProducesResponseType(typeof(HouseRulesDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<HouseRulesDto>> UpdateHouseRules(
        [FromRoute] string roomId,
        [FromBody] UpdateHouseRulesRequest request,
        CancellationToken ct)
    {
        var command = new UpdateHouseRulesCommand(
            LandlordId: User.GetRequiredUserId(),
            RoomId: roomId,
            Rules: request);

        var result = await _updateHouseRulesUseCase.ExecuteAsync(command, ct);
        return Ok(result);
    }

    [HttpGet("versions")]
    [ProducesResponseType(typeof(IReadOnlyList<HouseRulesDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<HouseRulesDto>>> ListHouseRulesVersions(
        [FromRoute] string roomId,
        CancellationToken ct)
    {
        var result = await _listHouseRulesVersionsUseCase.ExecuteAsync(
            User.GetRequiredUserId(),
            roomId,
            ct);

        return Ok(result);
    }
}
