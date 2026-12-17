using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Matches <c>LandlordDepositReceiptDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1
/// (UC-56, BR-PAY-15). Least-privilege projection with no payer PII or provider internals.
/// </summary>
public sealed record LandlordDepositReceiptDto(
    string PaymentOrderId,
    string RoomId,
    string RoomTitle,
    long AmountVnd,
    PaymentCurrency Currency,
    DateTime SucceededAtUtc);
