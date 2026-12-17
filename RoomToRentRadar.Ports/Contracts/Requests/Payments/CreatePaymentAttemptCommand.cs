namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Input of <c>operationId: createPaymentAttempt</c> (POST /api/me/payment-orders/{paymentOrderId}/attempts, UC-54, BR-PAY-07).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record CreatePaymentAttemptCommand(
    string PayerUserId,
    string PaymentOrderId,
    string? IfMatch,
    string PublicBaseUrl);
