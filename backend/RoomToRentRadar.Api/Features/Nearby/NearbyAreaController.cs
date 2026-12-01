using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Api.Features.Nearby;

[ApiController]
[Route("api/v1/amenities/nearby")]
[EnableRateLimiting(NearbyRateLimitPolicy.Name)]
public sealed class NearbyAreaController(INearbyAmenitiesUseCase nearbyUseCase) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(NearbyAmenitiesDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<NearbyAmenitiesDto>> GetNearby(
        [FromQuery] NearbyQueryParameters parameters,
        CancellationToken cancellationToken)
    {
        if (!NearbyQueryParser.TryParseCoordinates(
                parameters.Latitude,
                parameters.Longitude,
                out var latitude,
                out var longitude,
                out var problem))
        {
            return this.ToProblemResult(problem!);
        }

        if (!NearbyQueryParser.TryParseRadius(parameters.RadiusKm, out var radiusKm, out problem))
        {
            return this.ToProblemResult(problem!);
        }

        if (!AmenityCategoryResolver.TryResolve(parameters.Categories, out var categories, out problem))
        {
            return this.ToProblemResult(problem!);
        }

        var result = await nearbyUseCase.GetForLocationAsync(
            latitude,
            longitude,
            radiusKm,
            categories,
            cancellationToken);

        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return Problem(statusCode: StatusCodes.Status500InternalServerError);
    }
}
