namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Input of <c>operationId: resolvePaymentOrderReview</c>
/// (POST /api/admin/payment-orders/{paymentOrderId}/resolve-review, UC-57, BR-PAY-14).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record ResolvePaymentOrderReviewCommand(
    string AdminUserId,
    string PaymentOrderId,
    string? IfMatch,
    ResolvePaymentReviewRequest Request);
