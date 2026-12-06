using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Inbound;

public interface IPaymentCallbackUseCase
{
    /// <summary>Verifies and applies a SePay IPN webhook; the only path that moves payment state.</summary>
    Task<PaymentIpnResult> HandleIpnAsync(
        string? providedSecretKey,
        string rawJsonBody,
        CancellationToken cancellationToken);

    /// <summary>Verifies a browser return redirect without changing state.</summary>
    Task<PaymentReturnResult> HandleReturnAsync(
        Guid bookingId,
        string? result,
        CancellationToken cancellationToken);
}
