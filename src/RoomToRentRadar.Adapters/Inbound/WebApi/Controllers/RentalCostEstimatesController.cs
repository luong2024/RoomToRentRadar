using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.RateLimiting;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

[ApiController]
[Route("api/v1/rental-cost-estimates")]
[Authorize(Policy = AuthorizationPolicies.StudentOnly)]
[EnableRateLimiting(RateLimitingPolicies.RentalCostEstimates)]
[RentalCostModelValidationFilter]
[Produces("application/json")]
public sealed class RentalCostEstimatesController : ControllerBase
{
    private readonly ICalculateRentalCostUseCase _calculateUseCase;
    private readonly ICreateRentalCostEstimateUseCase _createUseCase;
    private readonly IGetMyRentalCostEstimatesUseCase _getMyUseCase;
    private readonly IGetRentalCostEstimateByIdUseCase _getByIdUseCase;
    private readonly IDeleteRentalCostEstimateUseCase _deleteUseCase;

    public RentalCostEstimatesController(
        ICalculateRentalCostUseCase calculateUseCase,
        ICreateRentalCostEstimateUseCase createUseCase,
        IGetMyRentalCostEstimatesUseCase getMyUseCase,
        IGetRentalCostEstimateByIdUseCase getByIdUseCase,
        IDeleteRentalCostEstimateUseCase deleteUseCase)
    {
        _calculateUseCase = calculateUseCase ?? throw new ArgumentNullException(nameof(calculateUseCase));
        _createUseCase = createUseCase ?? throw new ArgumentNullException(nameof(createUseCase));
        _getMyUseCase = getMyUseCase ?? throw new ArgumentNullException(nameof(getMyUseCase));
        _getByIdUseCase = getByIdUseCase ?? throw new ArgumentNullException(nameof(getByIdUseCase));
        _deleteUseCase = deleteUseCase ?? throw new ArgumentNullException(nameof(deleteUseCase));
    }

    [HttpPost("calculate")]
    [ProducesResponseType(typeof(RentalCostCalculationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public IActionResult Calculate([FromBody] RentalCostCalculationRequest? request)
    {
        if (!TryGetCurrentUserId(out _, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var result = _calculateUseCase.Execute(request.ToCommand());
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(RentalCostEstimateDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Create(
        [FromBody] CreateRentalCostEstimateRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new RequestValidationException("request", "Request body is required.");
        }

        var created = await _createUseCase.ExecuteAsync(tenantId, request.ToCommand(), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpGet]
    [ProducesResponseType(typeof(RentalCostEstimateListResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> GetMyEstimates(
        [FromQuery] int? pageSize = null,
        [FromQuery] string? continuationToken = null,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        var result = await _getMyUseCase.ExecuteAsync(tenantId, pageSize, continuationToken, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id}")]
    [ProducesResponseType(typeof(RentalCostEstimateDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        var result = await _getByIdUseCase.ExecuteAsync(tenantId, id, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(
        [FromRoute] string id,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var tenantId, out var authError))
        {
            return authError!;
        }

        await _deleteUseCase.ExecuteAsync(tenantId, id, cancellationToken);
        return NoContent();
    }

    private bool TryGetCurrentUserId(out Guid userId, out IActionResult? failureResult)
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;

        if (string.IsNullOrWhiteSpace(claim) || !Guid.TryParse(claim, out userId) || userId == Guid.Empty)
        {
            userId = Guid.Empty;
            failureResult = Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid user identifier (GUID) is missing or malformed in the security token.",
                Instance = HttpContext.Request.Path
            });
            return false;
        }

        failureResult = null;
        return true;
    }
}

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
