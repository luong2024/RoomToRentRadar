using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace RoomToRentRadar.Api.Configuration;

internal static class ProblemDetailsResultExtensions
{
    public static ObjectResult ToProblemResult(this ControllerBase controller, ProblemDetails problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return controller.Problem(
            statusCode: problem.Status is > 0 ? problem.Status.Value : StatusCodes.Status500InternalServerError,
            title: problem.Title,
            detail: problem.Detail,
            type: problem.Type,
            instance: problem.Instance,
            extensions: problem.Extensions);
    }
}
