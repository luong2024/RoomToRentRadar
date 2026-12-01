using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Responses.Favourites;
using RoomToRentRadar.Ports.Inbound.UseCases.Favourites;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// User-scoped favourites endpoints (US06 AC1–AC3, UC-10, UC-11, BR-FAV-01..04).
/// </summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicies.StudentPolicy)]
[Route("api/me/favourites")]
public sealed class FavouritesController : ControllerBase
{
    private readonly IListMyFavouritesUseCase _listMyFavouritesUseCase;
    private readonly IAddFavouriteUseCase _addFavouriteUseCase;
    private readonly IRemoveFavouriteUseCase _removeFavouriteUseCase;

    public FavouritesController(
        IListMyFavouritesUseCase listMyFavouritesUseCase,
        IAddFavouriteUseCase addFavouriteUseCase,
        IRemoveFavouriteUseCase removeFavouriteUseCase)
    {
        _listMyFavouritesUseCase = listMyFavouritesUseCase ?? throw new ArgumentNullException(nameof(listMyFavouritesUseCase));
        _addFavouriteUseCase = addFavouriteUseCase ?? throw new ArgumentNullException(nameof(addFavouriteUseCase));
        _removeFavouriteUseCase = removeFavouriteUseCase ?? throw new ArgumentNullException(nameof(removeFavouriteUseCase));
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<FavouriteDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<FavouriteDto>>> ListMyFavourites(
        [FromQuery] string? campusId = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        var result = await _listMyFavouritesUseCase.ExecuteAsync(userId, campusId, pageNumber, pageSize, ct);
        return Ok(result);
    }

    [HttpPut("{roomId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddFavourite(string roomId, CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        await _addFavouriteUseCase.ExecuteAsync(userId, roomId, ct);
        return NoContent();
    }

    [HttpDelete("{roomId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RemoveFavourite(string roomId, CancellationToken ct = default)
    {
        var userId = User.GetRequiredUserId();
        await _removeFavouriteUseCase.ExecuteAsync(userId, roomId, ct);
        return NoContent();
    }
}
