using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Ports.Contracts.Responses.Payments;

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
