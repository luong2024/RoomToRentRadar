using System.Net;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;

namespace RoomToRentRadar.Client.Adapters.Mocks;

/// <summary>
/// Deterministic in-memory <see cref="IPaymentGateway"/> for Debug builds (<c>UseMocks = true</c>).
/// Mirrors the payer payment-order contract (US15, ADR-016, BR-PAY-01..07, BR-PAY-12): only
/// <c>RoomDeposit</c> orders, idempotent create replay, optimistic version checks and at most three attempts.
/// </summary>
public sealed class MockPaymentGateway : IPaymentGateway
{
    public const long DepositAmountVnd = 500_000;
    private const int MaxAttempts = 3;
    private const int OrderExpiryMinutes = 15;
    private const int CheckoutActionTtlMinutes = 5;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, PaymentOrderDetailDto> _orders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _orderSequences = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _orderIdByIdempotencyKey = new(StringComparer.Ordinal);
    private long _nextSequence;

    public Task<PaymentOrderDetailDto> CreatePaymentOrderAsync(
        CreatePaymentOrderRequest request,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        // BR-PAY-01 / GUARDRAILS §1.5.1: explicit whitelist; only RoomDeposit is collected online.
        if (!string.Equals(request.PurposeType, nameof(PaymentPurposeType.RoomDeposit), StringComparison.Ordinal))
        {
            throw new ApiException(
                "Payment purpose is not supported.",
                HttpStatusCode.BadRequest,
                ProblemCodes.PaymentInvalidPurpose);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.RoomId);
        var key = idempotencyKey.Trim();
        var roomId = request.RoomId.Trim();

        lock (_gate)
        {
            if (_orderIdByIdempotencyKey.TryGetValue(key, out var existingId))
            {
                // BR-PAY-05: a replay never re-serves the raw launch URL and keeps the stored version.
                return Task.FromResult(_orders[existingId] with { CheckoutAction = null });
            }

            var now = DateTime.UtcNow;
            var orderId = Guid.NewGuid().ToString("N");
            var order = new PaymentOrderDetailDto(
                PaymentOrderId: orderId,
                RoomId: roomId,
                PurposeType: PaymentPurposeType.RoomDeposit,
                AmountVnd: DepositAmountVnd,
                Currency: PaymentCurrency.VND,
                Provider: PaymentProvider.Mock,
                Status: PaymentOrderStatus.Created,
                AttemptCount: 1,
                CreatedAtUtc: now,
                ExpiresAtUtc: now.AddMinutes(OrderExpiryMinutes),
                SucceededAtUtc: null,
                CancelledAtUtc: null,
                ExpiredAtUtc: null,
                FailedAtUtc: null,
                ReviewReasonCode: null,
                CheckoutAction: BuildCheckoutAction(orderId, attemptNumber: 1, now.AddMinutes(CheckoutActionTtlMinutes)))
            {
                EtagVersion = 1
            };

            _orders.Add(orderId, order);
            _orderSequences.Add(orderId, ++_nextSequence);
            _orderIdByIdempotencyKey.Add(key, orderId);
            return Task.FromResult(order);
        }
    }

    public Task<PagedResult<PaymentOrderSummaryDto>> ListMyPaymentOrdersAsync(
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        lock (_gate)
        {
            var ordered = _orders.Values
                .OrderByDescending(order => order.CreatedAtUtc)
                .ThenByDescending(order => _orderSequences[order.PaymentOrderId])
                .ToList();
            var pageItems = ordered
                .Skip((pageNumber - 1) * pageSize)
                .Take(pageSize)
                .Select(ToSummary)
                .ToList();
            return Task.FromResult(new PagedResult<PaymentOrderSummaryDto>(
                pageItems,
                ordered.Count,
                pageNumber,
                pageSize));
        }
    }

    public Task<PaymentOrderDetailDto> GetMyPaymentOrderAsync(
        string paymentOrderId,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);

        lock (_gate)
        {
            var order = FindOrderOrThrow(paymentOrderId);
            return Task.FromResult(order with { CheckoutAction = null });
        }
    }

    public Task<PaymentOrderDetailDto> CreatePaymentAttemptAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedVersion, 1);

        lock (_gate)
        {
            var order = FindOrderOrThrow(paymentOrderId);
            EnsureExpectedVersion(order, expectedVersion);

            if (order.AttemptCount >= MaxAttempts)
            {
                throw new ApiException(
                    "Payment attempt limit reached.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.PaymentAttemptLimitReached);
            }

            if (!IsActive(order.Status))
            {
                throw new ApiException(
                    "Payment order is not active.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.PaymentInvalidState);
            }

            var now = DateTime.UtcNow;
            var nextAttempt = order.AttemptCount + 1;
            var updated = order with
            {
                AttemptCount = nextAttempt,
                Status = PaymentOrderStatus.Pending,
                CheckoutAction = BuildCheckoutAction(
                    order.PaymentOrderId,
                    nextAttempt,
                    now.AddMinutes(CheckoutActionTtlMinutes)),
                EtagVersion = (order.EtagVersion ?? 1) + 1
            };
            _orders[order.PaymentOrderId] = updated;
            return Task.FromResult(updated);
        }
    }

    public Task<PaymentOrderDetailDto> CancelPaymentOrderAsync(
        string paymentOrderId,
        long expectedVersion,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentOrderId);
        ArgumentOutOfRangeException.ThrowIfLessThan(expectedVersion, 1);

        lock (_gate)
        {
            var order = FindOrderOrThrow(paymentOrderId);
            EnsureExpectedVersion(order, expectedVersion);

            if (!IsActive(order.Status))
            {
                throw new ApiException(
                    "Payment order is not in a cancellable state.",
                    HttpStatusCode.Conflict,
                    ProblemCodes.PaymentInvalidState);
            }

            var updated = order with
            {
                Status = PaymentOrderStatus.Cancelled,
                CancelledAtUtc = DateTime.UtcNow,
                CheckoutAction = null,
                EtagVersion = (order.EtagVersion ?? 1) + 1
            };
            _orders[order.PaymentOrderId] = updated;
            return Task.FromResult(updated);
        }
    }

    private PaymentOrderDetailDto FindOrderOrThrow(string paymentOrderId)
    {
        var normalizedId = paymentOrderId.Trim();
        return _orders.TryGetValue(normalizedId, out var order)
            ? order
            : throw new ApiException(
                "Payment order was not found.",
                HttpStatusCode.NotFound,
                ProblemCodes.NotFound);
    }

    private static void EnsureExpectedVersion(PaymentOrderDetailDto order, long expectedVersion)
    {
        if ((order.EtagVersion ?? 1) != expectedVersion)
        {
            throw new ApiException(
                "Payment order version does not match.",
                HttpStatusCode.PreconditionFailed,
                ProblemCodes.EtagMismatch);
        }
    }

    private static bool IsActive(PaymentOrderStatus status) =>
        status is PaymentOrderStatus.Created or PaymentOrderStatus.Pending;

    private static PaymentOrderSummaryDto ToSummary(PaymentOrderDetailDto order) =>
        new(
            order.PaymentOrderId,
            order.RoomId,
            order.PurposeType,
            order.AmountVnd,
            order.Currency,
            order.Provider,
            order.Status,
            order.CreatedAtUtc,
            order.ExpiresAtUtc,
            order.SucceededAtUtc);

    private static PaymentCheckoutActionDto BuildCheckoutAction(
        string paymentOrderId,
        int attemptNumber,
        DateTime expiresAtUtc) =>
        new(
            "ServerLandingPage",
            $"https://mock.payments.local/api/payments/checkout/{CreateLaunchToken(paymentOrderId, attemptNumber)}",
            expiresAtUtc);

    private static string CreateLaunchToken(string paymentOrderId, int attemptNumber)
    {
        // BR-PAY-05: deterministic 256-bit mock token encoded as an unpadded 43-char base64url value.
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{paymentOrderId}:{attemptNumber}"));
        return Convert.ToBase64String(hash)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
