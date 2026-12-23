using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

public enum DepositIdempotencyReserveOutcome
{
    Reserved = 0,
    ReplayExisting = 1,
    FingerprintMismatch = 2,
    InProgress = 3
}

public enum DepositIdempotencyCommitOutcome
{
    Committed = 0,
    LeaseLost = 1
}

public sealed record DepositIdempotencyRecord(
    Guid StudentId,
    string IdempotencyKeyHash,
    string RequestFingerprint,
    Guid TransactionId,
    string TransactionCode,
    string RoomId,
    bool IsCommitted,
    bool IsAbandoned,
    DateTimeOffset LeaseExpiresAtUtc,
    string? ConcurrencyToken,
    long LeaseVersion = 1,
    bool IsGatewayAuthorized = false);

public sealed record DepositIdempotencyReserveResult(
    DepositIdempotencyReserveOutcome Outcome,
    DepositIdempotencyRecord Record);

public enum DepositRoomReservationOutcome
{
    Reserved = 0,
    StudentAlreadyHasActiveDeposit = 1,
    RoomCapacityReached = 2,
    DuplicateTransaction = 3
}

public sealed record DepositRoomReservationResult(
    DepositRoomReservationOutcome Outcome,
    DepositTransaction? Transaction);

public sealed record DepositWebhookRecord(
    string EventKey,
    string Provider,
    string? ProviderTransactionId,
    string? ProviderResponseCode,
    DateTimeOffset ProcessedAtUtc);

public enum DepositWebhookApplyOutcome
{
    Applied = 0,
    DuplicateEvent = 1,
    ConcurrencyConflict = 2
}

public sealed record DepositWebhookApplyResult(
    DepositWebhookApplyOutcome Outcome,
    DepositTransaction? Transaction);

/// <summary>
/// Outbound persistence port for sandbox deposit transactions, atomic idempotency,
/// room capacity reservation, and atomic webhook deduplication (US21 / T21.1).
/// </summary>
public interface IDepositTransactionRepository
{
    Task<DepositIdempotencyReserveResult> ReserveIdempotencyAsync(
        Guid studentId,
        string idempotencyKeyHash,
        string requestFingerprint,
        Guid candidateTransactionId,
        string candidateTransactionCode,
        string roomId,
        DateTimeOffset leaseExpiresAtUtc,
        CancellationToken cancellationToken = default);

    Task<bool> IsIdempotencyLeaseActiveAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default);

    Task<DepositIdempotencyCommitOutcome> TryCommitIdempotencyAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default);

    Task AbandonIdempotencyAsync(
        DepositIdempotencyRecord record,
        CancellationToken cancellationToken = default);

    Task<DepositRoomReservationResult> CreateInitiatingWithRoomCapacityAsync(
        DepositTransaction transaction,
        int effectiveRoomCapacity,
        DateTimeOffset utcNow,
        CancellationToken cancellationToken = default);

    Task<DepositTransaction?> GetByIdAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<DepositTransaction?> GetByTransactionCodeAsync(
        string transactionCode,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositSettlementNotification>> ListNotificationsAsync(
        Guid recipientId, int limit, string? before, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositTransaction>> ListStudentHistoryAsync(
        Guid studentId,
        int limit,
        DepositHistoryCursor? before,
        CancellationToken cancellationToken = default);

    Task<DepositTransaction?> GetActiveForStudentAndRoomAsync(
        Guid studentId,
        string roomId,
        CancellationToken cancellationToken = default);

    Task<bool> TryUpdateTransactionAsync(
        DepositTransaction transaction,
        CancellationToken cancellationToken = default);

    Task<DepositWebhookApplyResult> TryApplyWebhookAndUpdateAsync(
        DepositTransaction transaction,
        DepositWebhookRecord webhookRecord,
        CancellationToken cancellationToken = default);

    Task<bool> HasProcessedWebhookEventAsync(
        string roomId,
        string provider,
        string eventKey,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DepositTransaction>> ListPendingForReconciliationAsync(
        DateTimeOffset staleBeforeUtc,
        int maxCount,
        CancellationToken cancellationToken = default);
}
