namespace RoomToRentRadar.Ports.Models.Payments;

public static class PaymentLimits
{
    /// <summary>Maximum length of merchant invoice / transaction references stored in <c>payments.txn_ref</c>.</summary>
    public const int MaximumTxnRefLength = 34;

    public const string Currency = "VND";
}
