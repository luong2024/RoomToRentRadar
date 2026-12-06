namespace RoomToRentRadar.Ports.Models.Payments;

public sealed record PaymentRequest(
    Guid BookingId,
    Guid CustomerId,
    string TxnRef,
    long Amount,
    string OrderInfo,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc);
