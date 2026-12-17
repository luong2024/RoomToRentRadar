using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Api.Authorization;
using RoomToRentRadar.Api.Helpers;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;

namespace RoomToRentRadar.Api.Controllers;

/// <summary>
/// Admin payment-order queue, detail and review resolution (UC-57, BR-PAY-14/15): thin HTTP mapping
/// over the admin use cases with <see cref="AuthorizationPolicies.AdminPolicy"/> and rate limiting.
/// </summary>
[ApiController]
[Route("api/admin/payment-orders")]
[Authorize(Policy = AuthorizationPolicies.AdminPolicy)]
[EnableRateLimiting("payments")]
public sealed class AdminPaymentsController : ControllerBase
{
    private const string IfMatchHeaderName = "If-Match";

    private readonly IListAdminPaymentOrdersUseCase _listAdminPaymentOrdersUseCase;
    private readonly IGetAdminPaymentOrderUseCase _getAdminPaymentOrderUseCase;
    private readonly IResolvePaymentOrderReviewUseCase _resolvePaymentOrderReviewUseCase;

    public AdminPaymentsController(
        IListAdminPaymentOrdersUseCase listAdminPaymentOrdersUseCase,
        IGetAdminPaymentOrderUseCase getAdminPaymentOrderUseCase,
        IResolvePaymentOrderReviewUseCase resolvePaymentOrderReviewUseCase)
    {
        ArgumentNullException.ThrowIfNull(listAdminPaymentOrdersUseCase);
        ArgumentNullException.ThrowIfNull(getAdminPaymentOrderUseCase);
        ArgumentNullException.ThrowIfNull(resolvePaymentOrderReviewUseCase);

        _listAdminPaymentOrdersUseCase = listAdminPaymentOrdersUseCase;
        _getAdminPaymentOrderUseCase = getAdminPaymentOrderUseCase;
        _resolvePaymentOrderReviewUseCase = resolvePaymentOrderReviewUseCase;
    }

    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AdminPaymentOrderSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<PagedResult<AdminPaymentOrderSummaryDto>>> ListAdminPaymentOrders(
        [FromQuery] PaymentOrderStatus? status,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var query = new ListAdminPaymentOrdersQuery(status, pageNumber, pageSize);
        var result = await _listAdminPaymentOrdersUseCase.ExecuteAsync(query, ct);
        return Ok(result);
    }

    [HttpGet("{paymentOrderId}")]
    [ProducesResponseType(typeof(AdminPaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AdminPaymentOrderDetailDto>> GetAdminPaymentOrder(
        [FromRoute] string paymentOrderId,
        CancellationToken ct = default)
    {
        var result = await _getAdminPaymentOrderUseCase.ExecuteAsync(
            new GetAdminPaymentOrderQuery(paymentOrderId), ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result.Data);
    }

    [HttpPost("{paymentOrderId}/resolve-review")]
    [ProducesResponseType(typeof(AdminPaymentOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status412PreconditionFailed)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status428PreconditionRequired)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<AdminPaymentOrderDetailDto>> ResolvePaymentOrderReview(
        [FromRoute] string paymentOrderId,
        [FromBody] ResolvePaymentReviewRequest request,
        CancellationToken ct = default)
    {
        var command = new ResolvePaymentOrderReviewCommand(
            User.GetRequiredUserId(),
            paymentOrderId,
            GetHeaderValue(IfMatchHeaderName),
            request);

        var result = await _resolvePaymentOrderReviewUseCase.ExecuteAsync(command, ct);
        EtagHelper.SetConcurrencyEtag(Response, result.Version);
        return Ok(result.Data);
    }

    private string? GetHeaderValue(string headerName) =>
        Request.Headers.TryGetValue(headerName, out var values) && values.Count > 0
            ? values[0]
            : null;
}
