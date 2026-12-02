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
[Route("api/v1/saved-searches")]
[Route("api/saved-searches")]
[Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
[Produces("application/json")]
public sealed class SavedSearchesController : ControllerBase
{
    private readonly ICreateSavedSearchUseCase _createUseCase;
    private readonly IGetMySavedSearchesUseCase _getMyUseCase;
    private readonly IGetSavedSearchByIdUseCase _getByIdUseCase;
    private readonly IUpdateSavedSearchUseCase _updateUseCase;
    private readonly IUpdateSavedSearchAlertRuleUseCase _updateAlertRuleUseCase;
    private readonly IDeleteSavedSearchUseCase _deleteUseCase;

    public SavedSearchesController(
        ICreateSavedSearchUseCase createUseCase,
        IGetMySavedSearchesUseCase getMyUseCase,
        IGetSavedSearchByIdUseCase getByIdUseCase,
        IUpdateSavedSearchUseCase updateUseCase,
        IUpdateSavedSearchAlertRuleUseCase updateAlertRuleUseCase,
        IDeleteSavedSearchUseCase deleteUseCase)
    {
        _createUseCase = createUseCase ?? throw new ArgumentNullException(nameof(createUseCase));
        _getMyUseCase = getMyUseCase ?? throw new ArgumentNullException(nameof(getMyUseCase));
        _getByIdUseCase = getByIdUseCase ?? throw new ArgumentNullException(nameof(getByIdUseCase));
        _updateUseCase = updateUseCase ?? throw new ArgumentNullException(nameof(updateUseCase));
        _updateAlertRuleUseCase = updateAlertRuleUseCase ?? throw new ArgumentNullException(nameof(updateAlertRuleUseCase));
        _deleteUseCase = deleteUseCase ?? throw new ArgumentNullException(nameof(deleteUseCase));
    }

    [HttpGet]
    [ProducesResponseType(typeof(SavedSearchListResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetMySavedSearches(CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        var result = await _getMyUseCase.ExecuteAsync(userId, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{savedSearchId:guid}")]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetSavedSearchById(
        [FromRoute] Guid savedSearchId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        var result = await _getByIdUseCase.ExecuteAsync(userId, savedSearchId, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateSavedSearch(
        [FromBody] CreateSavedSearchRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (request is null || request.Criteria is null)
        {
            throw new RequestValidationException("criteria", "Request body and search criteria are required.");
        }

        var command = new CreateSavedSearchCommand(
            Name: request.Name,
            Criteria: request.Criteria.ToDto(),
            AlertEnabled: request.AlertEnabled,
            DailyLimit: request.DailyLimit);

        var created = await _createUseCase.ExecuteAsync(userId, command, cancellationToken);
        return CreatedAtAction(
            nameof(GetSavedSearchById),
            new { savedSearchId = created.Id },
            created);
    }

    [HttpPut("{savedSearchId:guid}")]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSavedSearch(
        [FromRoute] Guid savedSearchId,
        [FromBody] UpdateSavedSearchRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (request is null || request.Criteria is null)
        {
            throw new RequestValidationException("criteria", "Request body and search criteria are required.");
        }

        var command = new UpdateSavedSearchCommand(
            Name: request.Name,
            Criteria: request.Criteria.ToDto());

        var updated = await _updateUseCase.ExecuteAsync(userId, savedSearchId, command, cancellationToken);
        return Ok(updated);
    }

    [HttpPatch("{savedSearchId:guid}/alert-rule")]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateAlertRule(
        [FromRoute] Guid savedSearchId,
        [FromBody] UpdateSavedSearchAlertRuleRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("alertRule", "Request body is required.");
        }

        var command = new UpdateSavedSearchAlertRuleCommand(
            Status: request.Status,
            DailyLimit: request.DailyLimit);

        var updated = await _updateAlertRuleUseCase.ExecuteAsync(userId, savedSearchId, command, cancellationToken);
        return Ok(updated);
    }

    [HttpDelete("{savedSearchId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSavedSearch(
        [FromRoute] Guid savedSearchId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var userId, out var authError))
        {
            return authError!;
        }

        await _deleteUseCase.ExecuteAsync(userId, savedSearchId, cancellationToken);
        return NoContent();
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
