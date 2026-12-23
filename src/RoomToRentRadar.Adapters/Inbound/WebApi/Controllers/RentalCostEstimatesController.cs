using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Filters;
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
