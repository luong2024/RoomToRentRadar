namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record CreatePaymentOrderCommand(
    string PayerUserId,
    string IdempotencyKey,
    CreatePaymentOrderRequest Request,
    string PublicBaseUrl);
