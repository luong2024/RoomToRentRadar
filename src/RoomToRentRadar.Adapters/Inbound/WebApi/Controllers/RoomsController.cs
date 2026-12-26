using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/rooms")]
[Produces("application/json")]
public class RoomsController : ControllerBase
{
    private readonly IGetRoomDetailsUseCase _getRoomDetailsUseCase;
    private readonly ISearchRoomsUseCase _searchRoomsUseCase;
    private readonly IRoutingService _routingService;

    public RoomsController(
        IGetRoomDetailsUseCase getRoomDetailsUseCase,
        ISearchRoomsUseCase searchRoomsUseCase,
        IRoutingService routingService)
    {
        _getRoomDetailsUseCase = getRoomDetailsUseCase ?? throw new ArgumentNullException(nameof(getRoomDetailsUseCase));
        _searchRoomsUseCase = searchRoomsUseCase ?? throw new ArgumentNullException(nameof(searchRoomsUseCase));
        _routingService = routingService ?? throw new ArgumentNullException(nameof(routingService));
    }

    /// <summary>
    /// [DEPRECATED] Tìm kiếm danh sách phòng trọ theo các tiêu chí lọc. Vui lòng chuyển sang sử dụng GET /api/v1/rooms.
    /// </summary>
    /// <remarks>Deprecated: Endpoint này được giữ lại tạm thời để tương thích ngược. Hãy sử dụng GET /api/v1/rooms.</remarks>
    /// <param name="query">Các tham số lọc và phân trang</param>
    /// <param name="cancellationToken">Token huỷ thao tác</param>
    /// <returns>Kết quả tìm kiếm bao gồm danh sách phòng, tổng số lượng, số trang và các bộ lọc đang kích hoạt</returns>
    [HttpGet]
    [AllowAnonymous]
    [Obsolete("Deprecated: Use GET /api/v1/rooms instead. This legacy endpoint will be removed in a future release.")]
    [ProducesResponseType(typeof(SearchRoomsResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Search([FromQuery] LegacyRoomSearchQuery query, CancellationToken cancellationToken)
    {
        try
        {
            var unified = await _searchRoomsUseCase.ExecuteUnifiedAsync(query.ToSearchRoomsQuery(), cancellationToken);
            return Ok(LegacyRoomSearchAdapter.ToLegacyResult(unified));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Yêu cầu không hợp lệ",
                Detail = ex.Message
            });
        }
        catch (CampusNotFoundException ex)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Campus không tồn tại",
                Detail = ex.Message
            });
        }
    }

    /// <summary>
    /// Lấy thông tin chi tiết của phòng trọ theo ID.
    /// </summary>
    /// <param name="id">Mã định danh của phòng</param>
    /// <param name="cancellationToken">Token huỷ thao tác</param>
    /// <returns>Dữ liệu chi tiết phòng trọ</returns>
    [HttpGet("{id}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RoomDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(string id, CancellationToken cancellationToken)
    {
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
            var roomDetails = await _getRoomDetailsUseCase.ExecuteAsync(id, isUserAuthenticated, cancellationToken);
            return Ok(roomDetails);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Yêu cầu không hợp lệ",
                Detail = ex.Message
            });
        }
        catch (NotFoundException ex)
        {
            return NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Phòng không tồn tại",
                Detail = ex.Message
            });
        }
    }

    /// <summary>
    /// Calculates driving distance, estimated travel time, and route geometry from a stored room to a destination.
    /// </summary>
    [HttpGet("{id}/travel-time")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingPolicies.Routing)]
    [ProducesResponseType(typeof(RouteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GetTravelTime(
        string id,
        [FromQuery] double? destinationLatitude,
        [FromQuery] double? destinationLongitude,
        CancellationToken cancellationToken)
    {
        var route = await _routingService.GetRouteForRoomAsync(
            id,
            destinationLatitude,
            destinationLongitude,
            cancellationToken);
        return Ok(route);
    }
}
