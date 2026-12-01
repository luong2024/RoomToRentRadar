using Microsoft.AspNetCore.Mvc;

namespace RoomToRentRadar.Api.Features.Nearby;

public static class NearbyProblemFactory
{
    public const string RateLimited = "nearby_rate_limited";

    public static ProblemDetails InvalidQuery(string code, string detail)
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid nearby amenities query",
            Detail = detail
        };
        problem.Extensions["code"] = code;
        return problem;
    }

    public static ProblemDetails RateLimitedProblem()
    {
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc6585#section-4",
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Too many nearby requests",
            Detail = "Nearby amenity requests are limited per client. Retry after a short delay."
        };
        problem.Extensions["code"] = RateLimited;
        return problem;
    }
}
