using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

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
