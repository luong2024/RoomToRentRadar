namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record CancelPaymentOrderCommand(
    string PayerUserId,
    string PaymentOrderId,
    string? IfMatch);
