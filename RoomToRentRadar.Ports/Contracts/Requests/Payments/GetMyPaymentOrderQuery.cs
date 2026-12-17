namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: getMyPaymentOrder</c> (GET /api/me/payment-orders/{paymentOrderId}, UC-54, BR-PAY-15).</summary>
public sealed record GetMyPaymentOrderQuery(
    string PayerUserId,
    string PaymentOrderId);
