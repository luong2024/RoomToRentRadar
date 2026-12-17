namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

/// <summary>
/// Input of <c>operationId: createPaymentOrder</c> (POST /api/me/payment-orders, UC-53, BR-PAY-01..05).
/// <see cref="PublicBaseUrl"/> is the API public HTTPS origin used to mint the one-time launch URL.
/// </summary>
public sealed record CreatePaymentOrderCommand(
    string PayerUserId,
    string IdempotencyKey,
    CreatePaymentOrderRequest Request,
    string PublicBaseUrl);
