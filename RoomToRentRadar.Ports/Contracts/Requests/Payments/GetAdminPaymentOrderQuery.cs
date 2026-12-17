namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>Input of <c>operationId: getAdminPaymentOrder</c> (GET /api/admin/payment-orders/{paymentOrderId}, UC-57, BR-PAY-15).</summary>
public sealed record GetAdminPaymentOrderQuery(
    string PaymentOrderId);
