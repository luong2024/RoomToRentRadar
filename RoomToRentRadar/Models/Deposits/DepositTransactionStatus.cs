namespace RoomToRentRadar.Models.Deposits;

/// <summary>
/// Client-side representation of the authoritative Backend T21.1 deposit transaction status enum,
/// plus an explicit Unrecognized fallback so unknown future statuses never default to success or failure.
/// </summary>
public enum DepositTransactionStatus
{
    Initiating = 0,
    Pending = 1,
    Unknown = 2,
    Succeeded = 3,
    Failed = 4,
    Expired = 5,
    RequiresManualReview = 6,
    Unrecognized = 7
}

/// <summary>
/// Maps raw Backend status strings to <see cref="DepositTransactionStatus"/> and evaluates lifecycle capabilities.
/// </summary>
public static class DepositTransactionStatusExtensions
{
    public static DepositTransactionStatus ParseStatus(string? rawStatus)
    {
        if (string.IsNullOrWhiteSpace(rawStatus))
        {
            return DepositTransactionStatus.Unrecognized;
        }

        return rawStatus.Trim() switch
        {
            var s when string.Equals(s, nameof(DepositTransactionStatus.Initiating), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Initiating,
            var s when string.Equals(s, nameof(DepositTransactionStatus.Pending), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Pending,
            var s when string.Equals(s, nameof(DepositTransactionStatus.Unknown), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Unknown,
            var s when string.Equals(s, nameof(DepositTransactionStatus.Succeeded), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Succeeded,
            var s when string.Equals(s, nameof(DepositTransactionStatus.Failed), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Failed,
            var s when string.Equals(s, nameof(DepositTransactionStatus.Expired), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.Expired,
            var s when string.Equals(s, nameof(DepositTransactionStatus.RequiresManualReview), StringComparison.OrdinalIgnoreCase)
                => DepositTransactionStatus.RequiresManualReview,
            _ => DepositTransactionStatus.Unrecognized
        };
    }

    /// <summary>
    /// Returns true for statuses that represent a completed lifecycle outcome.
    /// </summary>
    public static bool IsTerminal(this DepositTransactionStatus status) =>
        status is DepositTransactionStatus.Succeeded
            or DepositTransactionStatus.Failed
            or DepositTransactionStatus.Expired
            or DepositTransactionStatus.RequiresManualReview;

    /// <summary>
    /// Returns true for finalized settlement states that must never be overwritten by stale non-terminal responses.
    /// </summary>
    public static bool IsFinalizedSettlement(this DepositTransactionStatus status) =>
        status is DepositTransactionStatus.Succeeded or DepositTransactionStatus.RequiresManualReview;

    /// <summary>
    /// Returns true when Backend status allows starting a brand-new deposit attempt with a new idempotency key.
    /// Pending, Initiating, Unknown, Succeeded, RequiresManualReview, and Unrecognized must not spawn a new transaction.
    /// </summary>
    public static bool CanCreateReplacementTransaction(this DepositTransactionStatus status) =>
        status is DepositTransactionStatus.Failed or DepositTransactionStatus.Expired;

    public static bool CanContinuePayment(
        this DepositTransactionStatus status, DateTimeOffset? expiresAtUtc, DateTimeOffset nowUtc) =>
        status == DepositTransactionStatus.Pending && expiresAtUtc > nowUtc;

    /// <summary>
    /// Returns true when the transaction has not yet settled and should be reconciled/polled with Backend.
    /// </summary>
    public static bool RequiresStatusRefresh(this DepositTransactionStatus status) =>
        status is DepositTransactionStatus.Initiating
            or DepositTransactionStatus.Pending
            or DepositTransactionStatus.Unknown;
}
