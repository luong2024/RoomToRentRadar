using System.Text.Json.Serialization;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Matches <c>PaymentOrderDetailDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1 (BR-PAY-06, BR-PAY-15).
/// Never projects admin audit metadata, provider internals or launch token hashes.
/// </summary>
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
    /// <summary>Strong ETag version propagated from the response header outside the wire JSON (ADR-012).</summary>
    [JsonIgnore]
    public long? EtagVersion { get; init; }
}
