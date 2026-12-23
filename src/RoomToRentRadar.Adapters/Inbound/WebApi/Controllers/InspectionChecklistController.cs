using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/rooms/{roomId}/inspection-checklist")]
[Authorize(Policy = AuthorizationPolicies.StudentOnly)]
[Produces("application/json")]
public sealed class InspectionChecklistController : ControllerBase
{
    private readonly IGetInspectionChecklistUseCase _getUseCase;
    private readonly ISaveInspectionChecklistUseCase _saveUseCase;

    public InspectionChecklistController(
        IGetInspectionChecklistUseCase getUseCase,
        ISaveInspectionChecklistUseCase saveUseCase)
    {
        _getUseCase = getUseCase ?? throw new ArgumentNullException(nameof(getUseCase));
        _saveUseCase = saveUseCase ?? throw new ArgumentNullException(nameof(saveUseCase));
    }

    [HttpGet]
    [ProducesResponseType(typeof(InspectionChecklistDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetChecklist(
        [FromRoute] string roomId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        var result = await _getUseCase.ExecuteAsync(
            new GetInspectionChecklistQuery(tenantId, roomId),
            cancellationToken);
        return Ok(result);
    }

    [HttpPut]
    [ProducesResponseType(typeof(InspectionChecklistDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SaveChecklist(
        [FromRoute] string roomId,
        [FromBody] SaveInspectionChecklistRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        if (request.Items is not null && request.Items.Any(item => item is null))
        {
            throw new RequestValidationException("items", "Checklist items cannot contain null entries.");
        }

        var command = new SaveInspectionChecklistCommand(
            TenantId: tenantId,
            RoomId: roomId,
            Items: request.Items?.Select(item => new SaveInspectionChecklistItemCommand(
                Code: item.Code,
                IsCompleted: item.IsCompleted,
                Note: item.Note)).ToList());

        var result = await _saveUseCase.ExecuteAsync(command, cancellationToken);
        return Ok(result);
    }

    private bool TryGetCurrentUserId(out Guid userId, out IActionResult? failureResult)
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;

        if (string.IsNullOrWhiteSpace(claim) || !Guid.TryParse(claim, out userId) || userId == Guid.Empty)
        {
            userId = Guid.Empty;
            failureResult = Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid user identifier (GUID) is missing or malformed in the security token.",
                Instance = HttpContext.Request.Path
            });
            return false;
        }

        failureResult = null;
        return true;
    }
}
