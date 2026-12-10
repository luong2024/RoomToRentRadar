namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

[ApiController]
[Route("api/v1/rooms")]
public sealed class RoomListingsController : ControllerBase
{
    private readonly ISearchRoomsUseCase _searchRoomsUseCase;
    private readonly ISearchRoomsInPolygonUseCase? _searchRoomsInPolygonUseCase;

    public RoomListingsController(
        ISearchRoomsUseCase searchRoomsUseCase,
        ISearchRoomsInPolygonUseCase? searchRoomsInPolygonUseCase = null)
    {
        _searchRoomsUseCase = searchRoomsUseCase ?? throw new ArgumentNullException(nameof(searchRoomsUseCase));
        _searchRoomsInPolygonUseCase = searchRoomsInPolygonUseCase;
    }

    /// <summary>
    /// Browses, searches, and filters publicly published rental room listings (unified US01 + US04 endpoint).
    /// </summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PagedResult<RoomListingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoomsAsync(
        [FromQuery] GetRoomsQuery query,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _searchRoomsUseCase.ExecuteUnifiedAsync(query.ToSearchRoomsQuery(), cancellationToken);
            return Ok(result.Listings with { ActiveFilters = result.ActiveFilters });
        }
        catch (ArgumentException ex)
        {
            var problemDetails = new ValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["query"] = [ex.Message]
            })
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Failed",
                Detail = ex.Message
            };

            return BadRequest(problemDetails);
        }
        catch (ValidationException ex)
        {
            var problemDetails = new ValidationProblemDetails(ex.Errors.ToDictionary(k => k.Key, v => v.Value))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Failed",
                Detail = ex.Message
            };

            return BadRequest(problemDetails);
        }
        catch (CampusNotFoundException ex)
        {
            var problemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Campus Not Found",
                Detail = ex.Message
            };

            return NotFound(problemDetails);
        }
    }

    /// <summary>
    /// Searches for verified room listings within a drawn geographic polygon boundary.
    /// </summary>
    /// <param name="request">Polygon boundary coordinates and optional price/room filters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged list of matching room listings with coordinates for map pin display.</returns>
    [HttpPost("spatial-search")]
    [ProducesResponseType(typeof(PagedResult<SpatialRoomSearchResultDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SpatialSearchAsync(
        [FromBody] SpatialRoomSearchRequestDto request,
        CancellationToken cancellationToken)
    {
        if (_searchRoomsInPolygonUseCase is null)
        {
            return StatusCode(StatusCodes.Status501NotImplemented, new ProblemDetails
            {
                Status = StatusCodes.Status501NotImplemented,
                Title = "Service Unavailable",
                Detail = "Spatial search service is not configured."
            });
        }

        try
        {
            var result = await _searchRoomsInPolygonUseCase.ExecuteAsync(request, cancellationToken);
            return Ok(result);
        }
        catch (ValidationException ex)
        {
            var problemDetails = new ValidationProblemDetails(ex.Errors.ToDictionary(k => k.Key, v => v.Value))
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Failed",
                Detail = ex.Message
            };

            return BadRequest(problemDetails);
        }
    }
}
