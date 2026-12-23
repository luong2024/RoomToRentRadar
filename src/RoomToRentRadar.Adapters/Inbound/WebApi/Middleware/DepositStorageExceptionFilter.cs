using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Logging;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;

public sealed class DepositStorageExceptionFilter(ILogger<DepositStorageExceptionFilter> logger) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not CosmosException { StatusCode: HttpStatusCode.ServiceUnavailable } error)
        {
            return;
        }

        logger.LogWarning("Deposit storage unavailable. Substatus {Substatus}, activity {ActivityId}.",
            error.SubStatusCode, error.ActivityId);
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = "Deposit storage temporarily unavailable",
            Detail = "Please try again shortly.",
            Instance = context.HttpContext.Request.Path,
            Extensions = { ["code"] = "deposit_storage_unavailable" }
        };
        context.Result = new ObjectResult(problem) { StatusCode = problem.Status };
        context.ExceptionHandled = true;
    }
}
