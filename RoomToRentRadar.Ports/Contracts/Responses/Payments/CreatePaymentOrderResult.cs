namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Use-case result envelope for <c>createPaymentOrder</c>: carries the aggregate version for the ETag and
/// whether the response is an idempotent replay (<c>200</c> with <c>checkoutAction: null</c>, BR-PAY-04).
/// </summary>
public sealed record CreatePaymentOrderResult(
    PaymentOrderDetailDto Order,
    long Version,
    bool IsIdempotentReplay);
