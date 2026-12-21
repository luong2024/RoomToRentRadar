namespace RoomToRentRadar.Ports.Contracts.Requests.Payments;

public sealed record GetMyPaymentOrderQuery(
    string PayerUserId,
    string PaymentOrderId);
