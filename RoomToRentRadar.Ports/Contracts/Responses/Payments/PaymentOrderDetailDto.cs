using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record PaymentOrderDetailDto(
    string PaymentOrderId,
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
    DateTime? CancelledAtUtc,
    DateTime? ExpiredAtUtc,
    DateTime? FailedAtUtc,
    PaymentReviewReasonCode? ReviewReasonCode,
    PaymentCheckoutActionDto? CheckoutAction)
{
    [JsonIgnore]
    public long? EtagVersion { get; init; }
}
