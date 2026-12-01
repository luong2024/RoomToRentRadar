using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Api.Features.Listings;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Api.Features.Nearby;

[ApiController]
[Route("api/v1/listings/{listingId:guid}/nearby-amenities")]
[EnableRateLimiting(NearbyRateLimitPolicy.Name)]
public sealed class ListingNearbyController(INearbyAmenitiesUseCase nearbyUseCase) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(NearbyAmenitiesDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<NearbyAmenitiesDto>> GetNearby(
        Guid listingId,
        [FromQuery] NearbyQueryParameters parameters,
        CancellationToken cancellationToken)
    {
        if (!AmenityCategoryResolver.TryResolve(parameters.Categories, out var categories, out var problem))
        {
            return this.ToProblemResult(problem!);
        }

        var result = await nearbyUseCase.GetForListingAsync(listingId, categories, cancellationToken);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error!.Code == ListingErrorCodes.NotFound
            ? this.ToProblemResult(ListingProblemFactory.NotFound())
            : Problem(statusCode: StatusCodes.Status500InternalServerError);
    }
}
