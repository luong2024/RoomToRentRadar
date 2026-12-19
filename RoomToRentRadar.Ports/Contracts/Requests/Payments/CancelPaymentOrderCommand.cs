namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Input of <c>operationId: cancelPaymentOrder</c> (POST /api/me/payment-orders/{paymentOrderId}/cancel, UC-54, BR-PAY-12).
/// <see cref="IfMatch"/> is the raw strong <c>If-Match</c> header (ADR-012).
/// </summary>
public sealed record CancelPaymentOrderCommand(
    string PayerUserId,
    string PaymentOrderId,
    string? IfMatch);
