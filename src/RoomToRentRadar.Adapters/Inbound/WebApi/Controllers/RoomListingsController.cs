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
    /// Gets the full details of a room listing by identifier, masking landlord phone and Zalo for anonymous callers.
    /// </summary>
    [HttpGet("{id}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RoomDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRoomByIdAsync(
        string id,
        CancellationToken cancellationToken = default,
        [FromServices] IGetRoomDetailsUseCase? getRoomDetailsUseCase = null)
    {
        var resolvedUseCase = getRoomDetailsUseCase
            ?? HttpContext?.RequestServices?.GetService(typeof(IGetRoomDetailsUseCase)) as IGetRoomDetailsUseCase;
        if (resolvedUseCase is null)
        {
            return StatusCode(StatusCodes.Status501NotImplemented, new ProblemDetails
            {
                Status = StatusCodes.Status501NotImplemented,
                Title = "Service Unavailable",
                Detail = "Room detail service is not configured."
            });
        }

        var hasAuthorizationHeader = HttpContext?.Request.Headers.TryGetValue("Authorization", out var authorizationHeader) == true &&
            !string.IsNullOrWhiteSpace(authorizationHeader.ToString());
        var isUserAuthenticated = User?.Identity?.IsAuthenticated == true;
        if (hasAuthorizationHeader && !isUserAuthenticated)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid, active authentication token is required to access this resource.",
                Instance = HttpContext?.Request.Path
            });
        }

        try
        {
            var roomDetails = await resolvedUseCase.ExecuteAsync(id, isUserAuthenticated, cancellationToken);
            return Ok(roomDetails);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Validation Failed",
                Detail = ex.Message
            });
        }
        catch (NotFoundException ex)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Room Not Found",
                Detail = ex.Message
            });
        }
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
