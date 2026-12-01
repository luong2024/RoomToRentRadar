using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Configuration;
using RoomToRentRadar.Ports.Inbound;
using RoomToRentRadar.Ports.Models.Amenities;
using RoomToRentRadar.Ports.Models.Common;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Api.Features.Amenities;

/// <summary>
/// Nearby amenities for a listing detail section and for the map viewport
/// (US16). Both endpoints share the SQLite cache in <see cref="IAmenitiesUseCase"/>.
/// </summary>
[ApiController]
[Route("api/v1")]
[EnableRateLimiting(AmenitiesRateLimitPolicy.Name)]
public sealed class AmenitiesController(IAmenitiesUseCase amenitiesUseCase) : ControllerBase
{
    [HttpGet("listings/{listingId:guid}/amenities")]
    [ProducesResponseType(typeof(NearbyAmenitiesResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<NearbyAmenitiesResponse>> GetForListing(
        Guid listingId,
        CancellationToken cancellationToken)
    {
        var result = await amenitiesUseCase.GetForListingAsync(listingId, cancellationToken);
        return ToActionResult(result);
    }

    /// <param name="lat">WGS84 latitude in decimal degrees.</param>
    /// <param name="lng">WGS84 longitude in decimal degrees.</param>
    /// <param name="categories">Comma-separated categories; omitted means all six.</param>
    [HttpGet("amenities/nearby")]
    [ProducesResponseType(typeof(NearbyAmenitiesResponse), StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests, "application/problem+json")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError, "application/problem+json")]
    public async Task<ActionResult<NearbyAmenitiesResponse>> GetForArea(
        [FromQuery] string? lat,
        [FromQuery] string? lng,
        [FromQuery] string? categories,
        CancellationToken cancellationToken)
    {
        if (!TryParseCoordinate(lat, -90d, 90d, out var latitude)
            || !TryParseCoordinate(lng, -180d, 180d, out var longitude))
        {
            return this.ToProblemResult(AmenitiesProblemFactory.InvalidLocation(
                "lat and lng must be decimal degrees inside the valid WGS84 ranges."));
        }

        if (!TryParseCategories(categories, out var parsedCategories, out var invalidCategory))
        {
            return this.ToProblemResult(AmenitiesProblemFactory.InvalidCategory(
                $"Unknown amenity category '{invalidCategory}'. Valid values: "
                + string.Join(", ", AmenityCategoryWire.All) + "."));
        }

        var result = await amenitiesUseCase.GetForAreaAsync(
            new AreaAmenitiesQuery(latitude, longitude, parsedCategories),
            cancellationToken);

        return ToActionResult(result);
    }

    private ActionResult<NearbyAmenitiesResponse> ToActionResult(
        UseCaseResult<NearbyAmenitiesResponse> result)
    {
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        var problem = result.Error!.Code switch
        {
            AmenitiesErrorCodes.ListingNotFound => AmenitiesProblemFactory.NotFound(),
            AmenitiesErrorCodes.ListingMissingCoordinates => AmenitiesProblemFactory.MissingCoordinates(),
            AmenitiesErrorCodes.InvalidLocation => AmenitiesProblemFactory.InvalidLocation(result.Error.Message),
            AmenitiesErrorCodes.InvalidCategory => AmenitiesProblemFactory.InvalidCategory(result.Error.Message),
            _ => null
        };

        return problem is null
            ? Problem(statusCode: StatusCodes.Status500InternalServerError)
            : this.ToProblemResult(problem);
    }

    private static bool TryParseCoordinate(string? value, double min, double max, out double coordinate)
    {
        coordinate = 0d;
        return !string.IsNullOrWhiteSpace(value)
            && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out coordinate)
            && double.IsFinite(coordinate)
            && coordinate >= min
            && coordinate <= max;
    }

    private static bool TryParseCategories(
        string? value,
        out IReadOnlyList<AmenityCategory>? categories,
        out string? invalidCategory)
    {
        categories = null;
        invalidCategory = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var parsed = new List<AmenityCategory>();
        foreach (var part in value.Split(
                     ',',
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!AmenityCategoryWire.TryParse(part.ToLowerInvariant(), out var category))
            {
                invalidCategory = part;
                return false;
            }

            if (!parsed.Contains(category))
            {
                parsed.Add(category);
            }
        }

        categories = parsed.Count == 0 ? null : parsed;
        return true;
    }
}
