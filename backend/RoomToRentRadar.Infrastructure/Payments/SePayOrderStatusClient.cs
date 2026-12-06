using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Infrastructure.Payments;

/// <summary>
/// Queries SePay's server-to-server <c>GET /v1/order/detail/{txnRef}</c> endpoint
/// using HTTP Basic Auth (<c>merchant_id:secret_key</c>).
/// </summary>
internal sealed class SePayOrderStatusClient(
    SePayOptions options,
    IHttpClientFactory? httpClientFactory = null,
    ILogger<SePayOrderStatusClient>? logger = null)
{
    public const string HttpClientName = "SePay";

    public async Task<PaymentOrderStatusResult> GetOrderStatusAsync(
        string txnRef,
        CancellationToken cancellationToken)
    {
        if (!options.IsConfigured || string.IsNullOrWhiteSpace(txnRef))
        {
            return PaymentOrderStatusResult.Unconfigured();
        }

        var client = httpClientFactory?.CreateClient(HttpClientName);
        if (client is null)
        {
            return PaymentOrderStatusResult.Unconfigured();
        }

        var trimmedRef = txnRef.Trim();
        var requestUri = $"{options.ApiBaseUrl.TrimEnd('/')}/v1/order/detail/{Uri.EscapeDataString(trimmedRef)}";
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{options.MerchantId}:{options.SecretKey}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await client.SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return PaymentOrderStatusResult.NotFound();
            }

            if (!response.IsSuccessStatusCode)
            {
                logger?.LogWarning(
                    "SePay order status lookup for {TxnRef} returned HTTP {StatusCode}.",
                    trimmedRef,
                    (int)response.StatusCode);
                return PaymentOrderStatusResult.ProviderError();
            }

            var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                logger?.LogWarning("SePay order status lookup for {TxnRef} returned an empty body.", trimmedRef);
                return PaymentOrderStatusResult.ProviderError();
            }

            using var document = JsonDocument.Parse(rawJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("data", out var dataElement)
                || dataElement.ValueKind != JsonValueKind.Object)
            {
                logger?.LogWarning("SePay order status lookup for {TxnRef} returned an unexpected JSON shape.", trimmedRef);
                return PaymentOrderStatusResult.ProviderError();
            }

            var invoiceNumber = SePayJsonHelpers.ReadOptionalString(dataElement, "order_invoice_number") ?? trimmedRef;
            if (!dataElement.TryGetProperty("order_amount", out var amountElement)
                || !SePayJsonHelpers.TryParseVndAmount(amountElement, out var amount))
            {
                logger?.LogWarning("SePay order status lookup for {TxnRef} contained an invalid order_amount.", trimmedRef);
                return PaymentOrderStatusResult.ProviderError();
            }

            var orderStatus = SePayJsonHelpers.ReadOptionalString(dataElement, "order_status");
            var isCaptured = string.Equals(orderStatus, "CAPTURED", StringComparison.OrdinalIgnoreCase);

            string? firstTransactionId = null;
            if (dataElement.TryGetProperty("transactions", out var transactionsElement)
                && transactionsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var tx in transactionsElement.EnumerateArray())
                {
                    if (tx.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var txId = SePayJsonHelpers.ReadOptionalString(tx, "id")
                        ?? SePayJsonHelpers.ReadOptionalString(tx, "transaction_id");
                    if (string.IsNullOrWhiteSpace(txId))
                    {
                        continue;
                    }

                    firstTransactionId ??= txId;
                    var txStatus = SePayJsonHelpers.ReadOptionalString(tx, "transaction_status");
                    if (string.Equals(txStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
                    {
                        firstTransactionId = txId;
                        break;
                    }
                }
            }

            var providerTransactionId = firstTransactionId
                ?? SePayJsonHelpers.ReadOptionalString(dataElement, "order_id")
                ?? SePayJsonHelpers.ReadOptionalString(dataElement, "id");

            return PaymentOrderStatusResult.Found(
                new PaymentOrderStatus(invoiceNumber, amount, isCaptured, providerTransactionId));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger?.LogWarning(
                ex,
                "SePay order status lookup for {TxnRef} failed.",
                trimmedRef);
            return PaymentOrderStatusResult.ProviderError();
        }
    }
}
