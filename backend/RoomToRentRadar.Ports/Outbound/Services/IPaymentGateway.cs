using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPaymentGateway
{
    /// <summary>False when the merchant credentials are missing; checkout then reports unavailability.</summary>
    bool IsConfigured { get; }

    /// <summary>Builds the checkout endpoint URI and signed form fields for SePay checkout initialization.</summary>
    PaymentCheckoutPayload BuildCheckout(PaymentRequest request);

    /// <summary>Verifies the <c>X-Secret-Key</c> header in constant time and parses the SePay IPN JSON body.</summary>
    bool TryVerifyIpn(
        string? providedSecretKey,
        string rawJsonBody,
        out PaymentIpnData data,
        out bool isSecretValid);

    /// <summary>
    /// Queries SePay's order detail API to verify the authoritative payment state.
    /// Returns <c>null</c> when unconfigured, not found, or unreachable.
    /// </summary>
    Task<PaymentOrderStatus?> GetOrderStatusAsync(
        string txnRef,
        CancellationToken cancellationToken)
        => Task.FromResult<PaymentOrderStatus?>(null);
}
