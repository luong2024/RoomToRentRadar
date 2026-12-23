using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.DTOs;

public sealed record CreateDepositTransactionCommand(
    Guid StudentId,
    string RoomId,
    string IdempotencyKey);

public sealed record CreateDepositTransactionResult(
    DepositTransactionDto Transaction,
    bool IsIdempotentReplay);

public sealed record GetDepositTransactionQuery(
    Guid TransactionId,
    Guid ActorUserId,
    UserRole ActorRole);

public sealed record SandboxBankDetailsDto(string BankName, string AccountNumber, string AccountHolder);

public sealed record DepositPaymentDetailsDto(DepositTransactionDto Transaction, SandboxBankDetailsDto? BankDetails);

public sealed record DepositCancellationReconciliationPolicy(TimeSpan Window)
{
    public const int DefaultWindowHours = 24;
    public static DepositCancellationReconciliationPolicy Default { get; } = new(TimeSpan.FromHours(DefaultWindowHours));
}

public sealed record DepositSettlementNotification(
    Guid TransactionId,
    string TransactionCode,
    string RoomTitle,
    DepositTransactionStatus Status,
    DateTimeOffset CreatedAtUtc)
{
    // The transaction and state break ties without requiring a new composite index.
    public string OrderKey => FormattableString.Invariant($"{CreatedAtUtc.UtcTicks:D19}-{TransactionId:N}-{(int)Status}");

    public static bool IsValidCursor(string cursor)
    {
        if (cursor.Length > 64 || cursor.Split('-') is not [var ticks, var id, var state])
        {
            return false;
        }

        return ticks.Length == 19 && ticks.All(char.IsAsciiDigit) &&
            long.TryParse(ticks, out var time) && time <= DateTimeOffset.MaxValue.UtcTicks &&
            id.Equals(id.ToLowerInvariant(), StringComparison.Ordinal) &&
            Guid.TryParseExact(id, "N", out var transactionId) && transactionId != Guid.Empty &&
            state.Length == 1 && char.IsAsciiDigit(state[0]) &&
            (DepositTransactionStatus)(state[0] - '0') is DepositTransactionStatus.Succeeded
                or DepositTransactionStatus.Expired or DepositTransactionStatus.RequiresManualReview;
    }
}

public sealed record DepositNotificationPage(
    IReadOnlyList<DepositSettlementNotification> Items,
    string? NextCursor);

public sealed record DepositHistoryCursor(DateTimeOffset CreatedAtUtc, Guid TransactionId);

public sealed record DepositHistoryPage(
    IReadOnlyList<DepositTransactionDto> Items,
    DepositHistoryCursor? NextCursor);

public sealed record ReconcileDepositTransactionCommand(
    Guid TransactionId,
    Guid ActorUserId,
    UserRole ActorRole);

public sealed record ProcessDepositWebhookCommand(
    string Provider,
    string RawBody,
    IReadOnlyDictionary<string, string> Headers);

public sealed record ProcessDepositWebhookResult(
    bool Accepted,
    bool WasDuplicate,
    bool StateChanged,
    string OutcomeCode,
    DepositTransactionDto? Transaction);

public sealed record DepositReconciliationError(
    Guid TransactionId,
    string TransactionCode,
    string ErrorCode,
    string ErrorMessage,
    DateTimeOffset? NextReconcileAtUtc);

public sealed record ReconcilePendingDepositsResult(
    int InspectedCount,
    int UpdatedCount,
    int DeferredCount,
    IReadOnlyList<DepositReconciliationError>? Errors = null)
{
    public IReadOnlyList<DepositReconciliationError> Failures => Errors ?? [];
}

public sealed record DepositTransactionDto(
    Guid TransactionId,
    string TransactionCode,
    Guid StudentId,
    Guid LandlordId,
    string RoomId,
    string RoomTitle,
    decimal AmountVnd,
    string Currency,
    string Provider,
    string Environment,
    string ProviderOrderId,
    string? ProviderTransactionId,
    string? PaymentUrl,
    string Status,
    string? FailureCode,
    string? FailureReason,
    string? ManualReviewReason,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? PaidAtUtc,
    DateTimeOffset? LastReconciledAtUtc,
    int ReconciliationAttempts,
    string? PaymentQrPayload = null);
