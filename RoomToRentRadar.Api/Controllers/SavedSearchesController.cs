using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;
using RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>Saved searches and alert subscriptions (US05 AC4, US07 AC1/AC3, BR-SRCH-08, BR-ALR-01).</summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
[Route("api/me/saved-searches")]
public sealed class SavedSearchesController : ControllerBase
{
    private readonly IListMySavedSearchesUseCase _listUseCase;
    private readonly ICreateSavedSearchUseCase _createUseCase;
    private readonly IUpdateSavedSearchUseCase _updateUseCase;
    private readonly IDeleteSavedSearchUseCase _deleteUseCase;
    private readonly ISetSavedSearchAlertUseCase _setAlertUseCase;

    public SavedSearchesController(
        IListMySavedSearchesUseCase listUseCase,
        ICreateSavedSearchUseCase createUseCase,
        IUpdateSavedSearchUseCase updateUseCase,
        IDeleteSavedSearchUseCase deleteUseCase,
        ISetSavedSearchAlertUseCase setAlertUseCase)
    {
        ArgumentNullException.ThrowIfNull(listUseCase);
        ArgumentNullException.ThrowIfNull(createUseCase);
        ArgumentNullException.ThrowIfNull(updateUseCase);
        ArgumentNullException.ThrowIfNull(deleteUseCase);
        ArgumentNullException.ThrowIfNull(setAlertUseCase);
        _listUseCase = listUseCase;
        _createUseCase = createUseCase;
        _updateUseCase = updateUseCase;
        _deleteUseCase = deleteUseCase;
        _setAlertUseCase = setAlertUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<SavedSearchDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<SavedSearchDto>>> ListMySavedSearches(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var result = await _listUseCase.ExecuteAsync(userId, ct);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SavedSearchDto>> CreateSavedSearch(
        [FromBody] CreateSavedSearchRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var created = await _createUseCase.ExecuteAsync(userId, request, ct);
        return Created($"/api/me/saved-searches/{Uri.EscapeDataString(created.Id)}", created);
    }

    [HttpPut("{savedSearchId}")]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SavedSearchDto>> UpdateSavedSearch(
        string savedSearchId,
        [FromBody] UpdateSavedSearchRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var updated = await _updateUseCase.ExecuteAsync(userId, savedSearchId, request, ct);
        return Ok(updated);
    }

    [HttpDelete("{savedSearchId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSavedSearch(string savedSearchId, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _deleteUseCase.ExecuteAsync(userId, savedSearchId, ct);
        return NoContent();
    }

    [HttpPut("{savedSearchId}/alert")]
    [ProducesResponseType(typeof(SavedSearchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SavedSearchDto>> SetSavedSearchAlert(
        string savedSearchId,
        [FromBody] SetAlertStateRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var updated = await _setAlertUseCase.ExecuteAsync(userId, savedSearchId, request, ct);
        return Ok(updated);
    }
}
