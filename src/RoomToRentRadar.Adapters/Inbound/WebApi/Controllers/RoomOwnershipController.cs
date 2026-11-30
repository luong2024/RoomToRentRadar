using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

/// <summary>
/// Administrative controller responsible for room ownership assignment.
/// </summary>
[ApiController]
[Produces("application/json")]
public sealed class RoomOwnershipController : ControllerBase
{
    private readonly IAssignRoomLandlordUseCase _assignRoomLandlordUseCase;

    public RoomOwnershipController(IAssignRoomLandlordUseCase assignRoomLandlordUseCase)
    {
        _assignRoomLandlordUseCase = assignRoomLandlordUseCase ?? throw new ArgumentNullException(nameof(assignRoomLandlordUseCase));
    }

    [HttpPut("api/v1/rooms/{roomId}/landlord")]
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AssignLandlord(
        [FromRoute] string roomId,
        [FromBody] AssignRoomLandlordRequest request,
        CancellationToken cancellationToken)
    {
        await _assignRoomLandlordUseCase.ExecuteAsync(
            new AssignRoomLandlordCommand(roomId, request.LandlordId),
            cancellationToken);

        return NoContent();
    }
}
