namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record CreatePaymentAttemptCommand(
    string PayerUserId,
    string PaymentOrderId,
    string? IfMatch,
    string PublicBaseUrl);
