using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Ports.Outbound.Services;

public interface IPaymentIpnVerifier
{
    /// <summary>False when the dedicated IPN webhook secret key is missing.</summary>
    bool IsIpnConfigured { get; }

    /// <summary>Verifies the <c>X-Secret-Key</c> header against the dedicated IPN secret in constant time.</summary>
    bool TryVerifySecretKey(string? providedSecretKey);

    /// <summary>Verifies the <c>X-Secret-Key</c> header in constant time and parses the SePay IPN JSON body.</summary>
    bool TryVerifyIpn(
        string? providedSecretKey,
        string rawJsonBody,
        out PaymentIpnData data,
        out bool isSecretValid);
}
