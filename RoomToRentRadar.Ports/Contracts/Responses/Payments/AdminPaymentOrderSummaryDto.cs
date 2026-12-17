using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>Matches <c>AdminPaymentOrderSummaryDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (UC-57, BR-PAY-15).</summary>
public sealed record AdminPaymentOrderSummaryDto(
    string PaymentOrderId,
    string PayerUserId,
    string RoomId,
    PaymentPurposeType PurposeType,
    long AmountVnd,
    PaymentCurrency Currency,
    PaymentProvider Provider,
    PaymentOrderStatus Status,
    int AttemptCount,
    DateTime CreatedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime? SucceededAtUtc,
    PaymentReviewReasonCode? ReviewReasonCode);
