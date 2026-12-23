using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Filters;
using RoomToRentRadar.Application.Exceptions;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Filters;

/// <summary>
/// Intercepts ASP.NET Core JSON deserialization / model binding failures before ModelStateInvalidFilter
/// so invalid numeric formats or malformed JSON return the project's standard ProblemDetails + errors envelope.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class RentalCostModelValidationFilterAttribute : ActionFilterAttribute
{
    private static readonly HashSet<string> NumericFields = new(StringComparer.Ordinal)
    {
        "monthlyRent",
        "electricityCost",
        "waterCost",
        "internetCost",
        "serviceFee",
        "otherMonthlyFee",
        "securityDeposit",
        "movingFee",
        "otherUpfrontFee",
        "pageSize"
    };

    private static readonly HashSet<string> StringFields = new(StringComparer.Ordinal)
    {
        "title",
        "roomId"
    };

    public RentalCostModelValidationFilterAttribute()
    {
        // Run before ASP.NET Core's built-in ModelStateInvalidFilter (Order = -2000).
        Order = -3000;
    }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (context.ModelState.IsValid)
        {
            return;
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var entry in context.ModelState)
        {
            if (entry.Value.Errors.Count == 0)
            {
                continue;
            }

            var fieldName = NormalizeFieldKey(entry.Key);
            var message = BuildFieldErrorMessage(fieldName);
            errors[fieldName] = [message];
        }

        if (errors.Count == 0)
        {
            errors["request"] = ["Request body is invalid."];
        }

        throw new RequestValidationException(errors);
    }

    private static string NormalizeFieldKey(string rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return "request";
        }

        var key = rawKey.Trim();
        if (key.StartsWith("$.", StringComparison.Ordinal))
        {
            key = key[2..];
        }
        else if (key == "$")
        {
            return "request";
        }

        if (key.StartsWith("request.", StringComparison.OrdinalIgnoreCase))
        {
            key = key["request.".Length..];
        }

        if (string.IsNullOrWhiteSpace(key) || string.Equals(key, "request", StringComparison.OrdinalIgnoreCase))
        {
            return "request";
        }

        var dotIndex = key.LastIndexOf('.');
        if (dotIndex >= 0 && dotIndex < key.Length - 1)
        {
            key = key[(dotIndex + 1)..];
        }

        return JsonNamingPolicy.CamelCase.ConvertName(key);
    }

    private static string BuildFieldErrorMessage(string fieldName)
    {
        if (NumericFields.Contains(fieldName))
        {
            return $"{fieldName} must be a valid number.";
        }

        if (StringFields.Contains(fieldName))
        {
            return $"{fieldName} must be a valid string.";
        }

        return "Request body must be valid JSON.";
    }
}
