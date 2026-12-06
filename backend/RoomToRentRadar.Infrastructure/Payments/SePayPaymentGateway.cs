using Microsoft.Extensions.Logging;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure.Payments;

/// <summary>
/// SePay Payment Gateway adapter combining checkout signing, IPN webhook verification,
/// and active server-to-server order status lookup.
/// </summary>
public sealed class SePayPaymentGateway(
    SePayOptions options,
    IHttpClientFactory? httpClientFactory = null,
    ILoggerFactory? loggerFactory = null) : IPaymentGateway
{
    public const string HttpClientName = SePayOrderStatusClient.HttpClientName;

    private readonly SePayCheckoutSigner _checkoutSigner = new(options);
    private readonly SePayIpnParser _ipnParser = new(options);
    private readonly SePayOrderStatusClient _orderStatusClient = new(
        options,
        httpClientFactory,
        loggerFactory?.CreateLogger<SePayOrderStatusClient>());

    public bool IsConfigured => options.IsConfigured;

    public bool IsIpnConfigured => _ipnParser.IsIpnConfigured;

    public PaymentCheckoutPayload BuildCheckout(PaymentRequest request)
        => _checkoutSigner.BuildCheckout(request);

    public bool TryVerifySecretKey(string? providedSecretKey)
        => _ipnParser.TryVerifySecretKey(providedSecretKey);

    public bool TryVerifyIpn(
        string? providedSecretKey,
        string rawJsonBody,
        out PaymentIpnData data,
        out bool isSecretValid)
        => _ipnParser.TryVerifyIpn(providedSecretKey, rawJsonBody, out data, out isSecretValid);

    public Task<PaymentOrderStatusResult> GetOrderStatusAsync(
        string txnRef,
        CancellationToken cancellationToken)
        => _orderStatusClient.GetOrderStatusAsync(txnRef, cancellationToken);
}
