using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RoomToRentRadar.Adapters.Inbound.WebApi.Authorization;
using RoomToRentRadar.Adapters.Inbound.WebApi.Contracts;
using RoomToRentRadar.Adapters.Inbound.WebApi.Middleware;
using RoomToRentRadar.Adapters.Outbound.Authentication;
using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Adapters.Inbound.WebApi.Controllers;

/// <summary>
/// Inbound REST adapter for Sandbox deposit transactions (US21 / T21.1).
/// Never accepts client-supplied amounts, landlord IDs, student IDs, or target statuses.
/// </summary>
[ApiController]
[Route("api/v1/deposits")]
[TypeFilter<DepositStorageExceptionFilter>]
[Produces("application/json")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DepositsController : ControllerBase
{
    private readonly ICreateDepositTransactionUseCase _createUseCase;
    private readonly IGetDepositTransactionUseCase _getUseCase;
    private readonly IReconcileDepositTransactionUseCase _reconcileUseCase;

    private readonly IDepositLookupUseCase _lookupUseCase;
    private readonly ICancelDepositTransactionUseCase _cancelUseCase;
    private readonly IGetDepositPaymentDetailsUseCase _paymentDetailsUseCase;

    public DepositsController(
        ICreateDepositTransactionUseCase createUseCase,
        IGetDepositTransactionUseCase getUseCase,
        IReconcileDepositTransactionUseCase reconcileUseCase,
        IDepositLookupUseCase lookupUseCase,
        ICancelDepositTransactionUseCase cancelUseCase,
        IGetDepositPaymentDetailsUseCase paymentDetailsUseCase)
    {
        _createUseCase = createUseCase ?? throw new ArgumentNullException(nameof(createUseCase));
        _getUseCase = getUseCase ?? throw new ArgumentNullException(nameof(getUseCase));
        _reconcileUseCase = reconcileUseCase ?? throw new ArgumentNullException(nameof(reconcileUseCase));
        _lookupUseCase = lookupUseCase;
        _cancelUseCase = cancelUseCase;
        _paymentDetailsUseCase = paymentDetailsUseCase;
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [EnableRateLimiting(DepositRateLimitingPolicies.CreateDeposit)]
    [ProducesResponseType(typeof(DepositTransactionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(DepositTransactionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(DepositTransactionResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create(
        [FromBody] CreateDepositTransactionRequest? request,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var studentId, out var authError))
        {
            return authError!;
        }

        if (request is null)
        {
            throw new DepositValidationException("request_required", "Request body is required.", "request");
        }

        var idempotencyKeys = Request.Headers["Idempotency-Key"];
        if (idempotencyKeys.Count != 1 || string.IsNullOrWhiteSpace(idempotencyKeys[0]))
        {
            throw new DepositValidationException(
                "idempotency_key_required",
                "A single non-empty Idempotency-Key header is required.",
                "idempotencyKey");
        }

        var result = await _createUseCase.ExecuteAsync(
            new CreateDepositTransactionCommand(
                StudentId: studentId,
                RoomId: request.RoomId,
                IdempotencyKey: idempotencyKeys[0]!),
            cancellationToken);

        var response = DepositTransactionResponse.FromDto(result.Transaction);
        if (result.IsIdempotentReplay)
        {
            return Ok(response);
        }

        if (string.Equals(result.Transaction.Status, nameof(DepositTransactionStatus.Unknown), StringComparison.Ordinal))
        {
            return StatusCode(StatusCodes.Status202Accepted, response);
        }

        return CreatedAtAction(nameof(GetById), new { transactionId = response.TransactionId }, response);
    }

    [HttpGet("{transactionId:guid}")]
    [Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
    [ProducesResponseType(typeof(DepositTransactionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        Guid transactionId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var actorUserId, out var authError) ||
            !TryGetCurrentUserRole(out var actorRole, out authError))
        {
            return authError!;
        }

        var dto = await _getUseCase.ExecuteAsync(
            new GetDepositTransactionQuery(transactionId, actorUserId, actorRole),
            cancellationToken);

        return Ok(DepositTransactionResponse.FromDto(dto));
    }

    [HttpGet("notifications")]
    [Authorize(Roles = AuthorizationPolicies.Roles.Student + "," + AuthorizationPolicies.Roles.Landlord)]
    [ProducesResponseType(typeof(DepositNotificationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetNotifications(
        CancellationToken cancellationToken, [FromQuery] int pageSize = 20, [FromQuery] string? before = null)
    {
        if (!TryGetCurrentUserId(out var recipientId, out var authError))
        {
            return authError!;
        }

        var page = await _lookupUseCase.GetNotificationsAsync(recipientId, pageSize, before, cancellationToken);
        return Ok(new DepositNotificationsResponse(page.Items.Select(item => new DepositNotificationResponse(
            item.TransactionId, item.TransactionCode, item.RoomTitle, item.Status.ToString(), item.CreatedAtUtc))
            .ToArray(), page.NextCursor));
    }

    [HttpGet("history")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(DepositHistoryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetHistory(
        CancellationToken cancellationToken,
        [FromQuery] int pageSize = 20,
        [FromQuery] DateTimeOffset? beforeCreatedAtUtc = null,
        [FromQuery] Guid? beforeTransactionId = null)
    {
        if (!TryGetCurrentUserId(out var studentId, out var authError))
        {
            return authError!;
        }

        var page = await _lookupUseCase.GetHistoryAsync(
            studentId, pageSize, beforeCreatedAtUtc, beforeTransactionId, cancellationToken);
        return Ok(new DepositHistoryResponse(
            page.Items.Select(DepositSummaryResponse.FromDto).ToArray(), page.NextCursor));
    }

    [HttpGet("active")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(DepositSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetActive([FromQuery] string? roomId, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var studentId, out var authError))
        {
            return authError!;
        }

        var transaction = await _lookupUseCase.GetActiveAsync(studentId, roomId, cancellationToken);
        return transaction is null ? NoContent() : Ok(DepositSummaryResponse.FromDto(transaction));
    }

    [HttpGet("{transactionId:guid}/payment-details")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [ProducesResponseType(typeof(DepositPaymentDetailsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> GetPaymentDetails(Guid transactionId, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var studentId, out var authError))
        {
            return authError!;
        }

        var details = await _paymentDetailsUseCase.ExecuteAsync(transactionId, studentId, cancellationToken);
        var transaction = details.Transaction;
        var bankDetails = details.BankDetails is { } bank
            ? new SandboxBankDetailsResponse(bank.BankName, bank.AccountNumber, bank.AccountHolder)
            : null;

        return Ok(new DepositPaymentDetailsResponse(
            transaction.TransactionId, transaction.TransactionCode, transaction.AmountVnd,
            transaction.Currency, transaction.Environment, transaction.ExpiresAtUtc,
            transaction.PaymentUrl, transaction.PaymentQrPayload, bankDetails));
    }

    [HttpPost("{transactionId:guid}/cancel")]
    [Authorize(Policy = AuthorizationPolicies.StudentOnly)]
    [EnableRateLimiting(DepositRateLimitingPolicies.ReconcileDeposit)]
    [ProducesResponseType(typeof(DepositSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> Cancel(Guid transactionId, CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var studentId, out var authError))
        {
            return authError!;
        }

        var transaction = await _cancelUseCase.ExecuteAsync(transactionId, studentId, cancellationToken);
        return Ok(DepositSummaryResponse.FromDto(transaction));
    }

    [HttpPost("{transactionId:guid}/reconcile")]
    [Authorize(Policy = AuthorizationPolicies.AuthenticatedUser)]
    [EnableRateLimiting(DepositRateLimitingPolicies.ReconcileDeposit)]
    [ProducesResponseType(typeof(DepositTransactionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status504GatewayTimeout)]
    public async Task<IActionResult> Reconcile(
        Guid transactionId,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(out var actorUserId, out var authError) ||
            !TryGetCurrentUserRole(out var actorRole, out authError))
        {
            return authError!;
        }

        var dto = await _reconcileUseCase.ExecuteAsync(
            new ReconcileDepositTransactionCommand(transactionId, actorUserId, actorRole),
            cancellationToken);

        return Ok(DepositTransactionResponse.FromDto(dto));
    }

    private bool TryGetCurrentUserId(out Guid userId, out IActionResult? failureResult)
    {
        var claim = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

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

    private bool TryGetCurrentUserRole(out UserRole role, out IActionResult? failureResult)
    {
        var roleClaim = User.FindFirst(ClaimTypes.Role)?.Value
            ?? User.FindFirst(AuthClaimTypes.Role)?.Value;

        try
        {
            role = UserRoleExtensions.ParseRole(roleClaim);
            failureResult = null;
            return true;
        }
        catch
        {
            role = default;
            failureResult = Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid user role claim is missing from the security token.",
                Instance = HttpContext.Request.Path
            });
            return false;
        }
    }
}
