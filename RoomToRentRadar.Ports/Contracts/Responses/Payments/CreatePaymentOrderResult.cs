namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record CreatePaymentOrderResult(
    PaymentOrderDetailDto Order,
    long Version,
    bool IsIdempotentReplay);
