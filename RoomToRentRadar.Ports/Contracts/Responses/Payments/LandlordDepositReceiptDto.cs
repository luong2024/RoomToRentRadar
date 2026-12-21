using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record LandlordDepositReceiptDto(
    string PaymentOrderId,
    string RoomId,
    string RoomTitle,
    long AmountVnd,
    PaymentCurrency Currency,
    DateTime SucceededAtUtc);
