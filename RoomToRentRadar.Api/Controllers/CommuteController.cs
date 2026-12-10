using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Api.Services.Commute;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>US09 / T09.1 — thời gian di chuyển từ phòng tới campus (MAUI T09.2 gọi qua <c>ICommuteApiService</c>).</summary>
[ApiController]
[Route("api/v1/listings/{listingId}/commute")]
[Produces("application/json")]
public sealed class CommuteController(ICommuteService commuteService) : ControllerBase
{
    /// <summary>GET /api/v1/listings/{listingId}/commute?campusId=ictu-main</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CommuteEstimateDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CommuteEstimateDto>> Get(
        string listingId,
        [FromQuery] string? campusId,
        CancellationToken cancellationToken)
    {
        var estimate = await commuteService.GetEstimateAsync(listingId, campusId, cancellationToken);
        return estimate is null
            ? Problem(
                title: "Không tìm thấy phòng",
                detail: $"Không tìm thấy tin đăng '{listingId}'.",
                statusCode: StatusCodes.Status404NotFound)
            : Ok(estimate);
    }
}
