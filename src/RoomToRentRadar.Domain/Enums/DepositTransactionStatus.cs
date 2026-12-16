namespace RoomToRentRadar.Domain.Enums;

/// <summary>
/// Lifecycle status of a sandbox deposit payment transaction (US21).
/// </summary>
public enum DepositTransactionStatus
{
    /// <summary>
    /// Durable local transaction intent persisted before invoking the external payment gateway.
    /// </summary>
    Initiating = 0,

    /// <summary>
    /// Payment initiation succeeded on the sandbox gateway and awaits student completion.
    /// </summary>
    Pending = 1,

    /// <summary>
    /// Outcome could not be confirmed due to a timeout, network error, or interrupted write;
    /// requires reconciliation with the payment gateway.
    /// </summary>
    Unknown = 2,

    /// <summary>
    /// Payment was cryptographically verified or reconciled as completed with matching amount and currency.
    /// Terminal financial state that never transitions backward.
    /// </summary>
    Succeeded = 3,

    /// <summary>
    /// Payment definitively failed or was rejected by the gateway or student.
    /// </summary>
    Failed = 4,

    /// <summary>
    /// Payment window expired and the gateway confirmed no completed payment.
    /// </summary>
    Expired = 5,

    /// <summary>
    /// A valid late payment confirmation arrived after the transaction had already reached
    /// Failed or Expired, or an operator review condition was flagged.
    /// </summary>
    RequiresManualReview = 6
}
