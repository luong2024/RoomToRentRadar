using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

/// <summary>
/// Matches <c>AdminPaymentAttemptDto</c> in <c>docs/api/openapi.payment.proposed.yaml</c> 1:1.
/// Never exposes launch token hashes or launch tokens.
/// </summary>
public sealed record AdminPaymentAttemptDto(
    string Id,
    int AttemptNumber,
    PaymentProvider Provider,
    string ProviderOrderRef,
    string? ProviderInternalOrderId,
    string? ProviderTransactionRef,
    PaymentAttemptStatus Status,
    DateTime? LaunchedAtUtc,
    DateTime? CompletedAtUtc,
    string? FailureCode,
    DateTime CreatedAtUtc);
