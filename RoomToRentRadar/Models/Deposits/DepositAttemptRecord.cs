namespace RoomToRentRadar.Models.Deposits;

/// <summary>
/// Non-sensitive local reference persisted per user account to support idempotent create retries,
/// browser return reconciliation, and recovery across app restarts without storing payment secrets.
/// </summary>
public sealed record DepositAttemptRecord(
    Guid UserId,
    string RoomId,
    string IdempotencyKey,
    Guid? TransactionId,
    string? TransactionCode,
    string? PaymentUrl,
    string? Status,
    decimal? DisplayedDepositAmountVnd,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset UpdatedAtUtc,
    bool BrowserLaunched = false,
    bool AwaitingAmountReconfirmation = false)
{
    public DepositTransactionStatus? ParsedStatus =>
        string.IsNullOrWhiteSpace(Status)
            ? null
            : DepositTransactionStatusExtensions.ParseStatus(Status);

    public bool HasTransactionId => TransactionId.HasValue && TransactionId.Value != Guid.Empty;

    /// <summary>
    /// True when the attempt has not reached a terminal Backend state and must be resumed or reconciled
    /// rather than replaced with a new idempotency key.
    /// </summary>
    public bool IsActive => ParsedStatus is null || !ParsedStatus.Value.IsTerminal();

    public DepositAttemptRecord WithTransaction(
        DepositTransactionDto transaction,
        bool awaitingAmountReconfirmation,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return this with
        {
            TransactionId = transaction.TransactionId,
            TransactionCode = transaction.TransactionCode,
            PaymentUrl = transaction.PaymentUrl ?? PaymentUrl,
            Status = transaction.Status,
            DisplayedDepositAmountVnd = transaction.AmountVnd,
            ExpiresAtUtc = transaction.ExpiresAtUtc,
            UpdatedAtUtc = utcNow,
            AwaitingAmountReconfirmation = awaitingAmountReconfirmation
        };
    }
}
