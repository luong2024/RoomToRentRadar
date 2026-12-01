using Microsoft.AspNetCore.Mvc;

namespace RoomToRentRadar.Api.Features.Amenities;

public static class NearbyAmenitiesProblemFactory
{
    public const string ListingMissingCoordinates = "listing_missing_coordinates";

    public const string RateLimited = "nearby_amenities_rate_limited";

    public static ProblemDetails MissingCoordinatesProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.21",
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "Listing has no coordinates",
            Detail = "Nearby amenities cannot be computed for a listing without coordinates."
        };
        problem.Extensions["code"] = ListingMissingCoordinates;
        return problem;
    }

    public static ProblemDetails RateLimitedProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc6585#section-4",
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many nearby amenities requests",
            Detail = "Nearby amenities requests are limited per user or client IP. Retry after a short delay."
        };
        problem.Extensions["code"] = RateLimited;
        return problem;
    }
}
