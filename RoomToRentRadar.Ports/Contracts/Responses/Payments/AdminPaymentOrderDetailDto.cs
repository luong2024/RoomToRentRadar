using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Matches <c>AdminPaymentOrderDetailDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1
/// (UC-57, BR-PAY-14/15). Admin-only projection with attempts and zero-PII webhook evidence.
/// </summary>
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
    /// <summary>Strong ETag version propagated from the response header outside the wire JSON (ADR-012).</summary>
    [JsonIgnore]
    public long? EtagVersion { get; init; }
}
