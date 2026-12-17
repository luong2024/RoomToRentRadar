using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>Matches <c>PaymentOrderSummaryDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-15).</summary>
public sealed record PaymentOrderSummaryDto(
    string PaymentOrderId,
    string RoomId,
    PaymentPurposeType PurposeType,
    long AmountVnd,
    PaymentCurrency Currency,
    PaymentProvider Provider,
    PaymentOrderStatus Status,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime? SucceededAtUtc);
