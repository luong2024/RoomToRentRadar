using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPaymentStatusReader
{
    /// <summary>False when the merchant credentials are missing.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Queries SePay's order detail API to verify the authoritative payment state.
    /// </summary>
    Task<PaymentOrderStatusResult> GetOrderStatusAsync(
        string txnRef,
        CancellationToken cancellationToken)
        => Task.FromResult(PaymentOrderStatusResult.Unconfigured());
}
