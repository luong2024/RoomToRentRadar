using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Payer payment-order endpoints (UC-53/UC-54, BR-PAY-01..07/12/15): thin HTTP mapping over the five
/// payer use cases with <see cref="AuthorizationPolicies.PaymentPayerPolicy"/> and rate limiting.
/// </summary>
[ApiController]
[Route("api/me/payment-orders")]
[Authorize(Policy = AuthorizationPolicies.PaymentPayerPolicy)]
[EnableRateLimiting("payments")]
public sealed class PaymentsController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";
    private const string IdempotencyKeyHeaderName = "Idempotency-Key";

    private readonly ICreatePaymentOrderUseCase _createPaymentOrderUseCase;
    private readonly IListMyPaymentOrdersUseCase _listMyPaymentOrdersUseCase;
    private readonly IGetMyPaymentOrderUseCase _getMyPaymentOrderUseCase;
    private readonly ICreatePaymentAttemptUseCase _createPaymentAttemptUseCase;
    private readonly ICancelPaymentOrderUseCase _cancelPaymentOrderUseCase;
    private readonly IConfiguration _configuration;

    public PaymentsController(
        ICreatePaymentOrderUseCase createPaymentOrderUseCase,
        IListMyPaymentOrdersUseCase listMyPaymentOrdersUseCase,
        IGetMyPaymentOrderUseCase getMyPaymentOrderUseCase,
        ICreatePaymentAttemptUseCase createPaymentAttemptUseCase,
        ICancelPaymentOrderUseCase cancelPaymentOrderUseCase,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(createPaymentOrderUseCase);
        ArgumentNullException.ThrowIfNull(listMyPaymentOrdersUseCase);
        ArgumentNullException.ThrowIfNull(getMyPaymentOrderUseCase);
        ArgumentNullException.ThrowIfNull(createPaymentAttemptUseCase);
        ArgumentNullException.ThrowIfNull(cancelPaymentOrderUseCase);
        ArgumentNullException.ThrowIfNull(configuration);

        _createPaymentOrderUseCase = createPaymentOrderUseCase;
        _listMyPaymentOrdersUseCase = listMyPaymentOrdersUseCase;
        _getMyPaymentOrderUseCase = getMyPaymentOrderUseCase;
        _createPaymentAttemptUseCase = createPaymentAttemptUseCase;
        _cancelPaymentOrderUseCase = cancelPaymentOrderUseCase;
        _configuration = configuration;
    }

    [HttpPost]
    [ProducesResponseType(typeof(PaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(PaymentOrderDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentOrderDetailDto>> CreatePaymentOrder(
        [FromBody] CreatePaymentOrderRequest request,
        CancellationToken ct = default)
    {
        var command = new CreatePaymentOrderCommand(
            User.GetRequiredUserId(),
            GetHeaderValue(IdempotencyKeyHeaderName) ?? string.Empty,
            request,
            PaymentPublicBaseUrlHelper.Resolve(_configuration, HttpContext));

        var result = await _createPaymentOrderUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);

        if (result.IsIdempotentReplay)
        {
            return Ok(result.Order);
        }

        return StatusCode(StatusCodes.Status201Created, result.Order);
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PaymentOrderSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PagedResult<PaymentOrderSummaryDto>>> ListMyPaymentOrders(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = new ListMyPaymentOrdersQuery(User.GetRequiredUserId(), pageNumber, pageSize);
        var result = await _listMyPaymentOrdersUseCase.ExecuteAsync(query, ct);
        return Ok(result);
    }

    [HttpGet("{paymentOrderId}")]
    [ProducesResponseType(typeof(PaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentOrderDetailDto>> GetMyPaymentOrder(
        [FromRoute] string paymentOrderId,
        CancellationToken ct = default)
    {
        var query = new GetMyPaymentOrderQuery(User.GetRequiredUserId(), paymentOrderId);
        var result = await _getMyPaymentOrderUseCase.ExecuteAsync(query, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result.Data);
    }

    [HttpPost("{paymentOrderId}/attempts")]
    [ProducesResponseType(typeof(PaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PaymentOrderDetailDto>> CreatePaymentAttempt(
        [FromRoute] string paymentOrderId,
        CancellationToken ct = default)
    {
        var command = new CreatePaymentAttemptCommand(
            User.GetRequiredUserId(),
            paymentOrderId,
            GetHeaderValue(IfMatchHeaderName),
            PaymentPublicBaseUrlHelper.Resolve(_configuration, HttpContext));

        var result = await _createPaymentAttemptUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result.Data);
    }

    [HttpPost("{paymentOrderId}/cancel")]
    [ProducesResponseType(typeof(PaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<PaymentOrderDetailDto>> CancelPaymentOrder(
        [FromRoute] string paymentOrderId,
        CancellationToken ct = default)
    {
        var command = new CancelPaymentOrderCommand(
            User.GetRequiredUserId(),
            paymentOrderId,
            GetHeaderValue(IfMatchHeaderName));

        var result = await _cancelPaymentOrderUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result.Data);
    }

    private string? GetHeaderValue(string headerName) =>
        Request.Headers.TryGetValue(headerName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
