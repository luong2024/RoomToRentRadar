using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Api.Features.Listings;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Listings;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Api.Features.Amenities;

[ApiController]
[Route("api/v1/listings/{listingId:guid}/nearby-amenities")]
[EnableRateLimiting(NearbyAmenitiesRateLimitPolicy.Name)]
public sealed class ListingNearbyAmenitiesController(INearbyAmenitiesUseCase useCase)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(NearbyAmenitiesDto), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<NearbyAmenitiesDto>> GetNearbyAmenities(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var result = await useCase.GetNearbyAmenitiesAsync(listingId, cancellationToken);

        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        return result.Error!.Code switch
        {
            ListingErrorCodes.NotFound => this.ToProblemResult(ListingProblemFactory.NotFound()),
            NearbyAmenitiesErrorCodes.ListingMissingCoordinates =>
                this.ToProblemResult(NearbyAmenitiesProblemFactory.MissingCoordinatesProblem()),
            _ => Problem(statusCode: StatusCodes.Status500InternalServerError)
        };
    }
}
