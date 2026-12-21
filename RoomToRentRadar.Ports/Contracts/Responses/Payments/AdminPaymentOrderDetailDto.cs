using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

public sealed record AdminPaymentOrderDetailDto(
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
    DateTime UpdatedAtUtc,
    DateTime ExpiresAtUtc,
    DateTime? SucceededAtUtc,
    DateTime? CancelledAtUtc,
    DateTime? ExpiredAtUtc,
    DateTime? FailedAtUtc,
    PaymentReviewReasonCode? ReviewReasonCode,
    string? ReviewedByUserId,
    DateTime? ReviewedAtUtc,
    string? ReviewResolutionNote,
    IReadOnlyList<AdminPaymentAttemptDto> Attempts,
    IReadOnlyList<AdminPaymentWebhookEventDto> WebhookEvents)
{
    [JsonIgnore]
    public long? EtagVersion { get; init; }
}
