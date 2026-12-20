namespace RoomToRentRadar.ViewModels.Deposits;

/// <summary>
/// Shared navigation query and parameter keys for the US21 / T21.2 deposit payment flow.
/// </summary>
public static class DepositNavigationKeys
{
    public const string RoomIdQueryKey = "roomId";
    public const string TransactionIdQueryKey = "transactionId";
    public const string FreshAttemptQueryKey = "fresh";
    public const string InitialTransactionParameter = "depositTransaction";
    public const string TriggerReconcileParameter = "triggerReconcile";
}
