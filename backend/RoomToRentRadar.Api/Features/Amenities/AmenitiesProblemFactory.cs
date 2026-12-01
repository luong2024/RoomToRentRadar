using Microsoft.AspNetCore.Mvc;
using RoomToRentRadar.Ports.Models.Amenities;

namespace RoomToRentRadar.Api.Features.Amenities;

public static class AmenitiesProblemFactory
{
    public const string RateLimitedCode = "amenities_rate_limited";

    public static ProblemDetails NotFound() => Create(
        StatusCodes.Status404NotFound,
        "https://tools.ietf.org/html/rfc9110#section-15.5.5",
        "Listing not found",
        "No published listing exists with the requested identifier.",
        AmenitiesErrorCodes.ListingNotFound);

    public static ProblemDetails MissingCoordinates() => Create(
        StatusCodes.Status422UnprocessableEntity,
        "https://tools.ietf.org/html/rfc9110#section-15.5.21",
        "Listing has no coordinates",
        "The listing has no usable coordinates, so nearby amenities cannot be computed.",
        AmenitiesErrorCodes.ListingMissingCoordinates);

    public static ProblemDetails InvalidLocation(string detail) => Create(
        StatusCodes.Status400BadRequest,
        "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        "Invalid map location",
        detail,
        AmenitiesErrorCodes.InvalidLocation);

    public static ProblemDetails InvalidCategory(string detail) => Create(
        StatusCodes.Status400BadRequest,
        "https://tools.ietf.org/html/rfc9110#section-15.5.1",
        "Invalid amenity category",
        detail,
        AmenitiesErrorCodes.InvalidCategory);

    public static ProblemDetails RateLimitedProblem() => Create(
        StatusCodes.Status429TooManyRequests,
        "https://tools.ietf.org/html/rfc6585#section-4",
        "Too many amenity requests",
        "Amenity requests are limited per client. Retry after a short delay.",
        RateLimitedCode);

    private static ProblemDetails Create(
        int status,
        string type,
        string title,
        string detail,
        string code)
    {
        var problem = new ProblemDetails
        {
            Type = type,
            Status = status,
            Title = title,
            Detail = detail
        };
        problem.Extensions["code"] = code;
        return problem;
    }
}
