using System.Security.Cryptography;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

public sealed class UnconfiguredPaymentProviderAdapter : IPaymentProviderPort
{
    private const string UnavailableMessage =
        "The payment provider is not configured or unavailable. Configure Payments:* keys to enable it.";

    public PaymentProvider Provider => PaymentProvider.SepayGateway;

    public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request) =>
        throw new PaymentProviderUnavailableException(UnavailableMessage);

    public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
        string providerOrderRef,
        CancellationToken ct = default) =>
        Task.FromException<PaymentProviderOrderLookupResult>(
            new PaymentProviderUnavailableException(UnavailableMessage));

    public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
        ReadOnlySpan<byte> rawBodyUtf8,
        string? secretKeyHeader)
    {
        var payloadSha256 = Convert.ToHexString(SHA256.HashData(rawBodyUtf8)).ToLowerInvariant();
        return PaymentWebhookAuthResult.Rejected(payloadSha256);
    }
}
