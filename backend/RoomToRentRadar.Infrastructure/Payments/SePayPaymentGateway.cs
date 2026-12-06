using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RoomToRentRadar.Ports.Models.Payments;
using RoomToRentRadar.Ports.Outbound.Services;

namespace RoomToRentRadar.Infrastructure.Payments;

/// <summary>
/// SePay Payment Gateway checkout initialization and IPN webhook verification.
/// Checkout fields follow SePay's <c>SignatureGenerator</c> specification: allowed
/// fields in exact insertion order formatted as <c>key=value</c> (without URL encoding),
/// joined with <c>,</c>, and signed with HMAC-SHA256 encoded as Base64.
/// </summary>
public sealed partial class SePayPaymentGateway(
    SePayOptions options,
    IHttpClientFactory? httpClientFactory = null) : IPaymentGateway
{
    public const string HttpClientName = "SePay";

    private const string CurrencyCode = "VND";
    private const string PurchaseOperation = "PURCHASE";
    private const int MaximumInvoiceLength = 100;

    private static readonly IReadOnlySet<string> AllowedSignedFields =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "merchant",
            "env",
            "operation",
            "payment_method",
            "order_amount",
            "currency",
            "order_invoice_number",
            "order_description",
            "customer_id",
            "success_url",
            "error_url",
            "cancel_url"
        };

    public bool IsConfigured => options.IsConfigured;

    public PaymentCheckoutPayload BuildCheckout(PaymentRequest request)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException("SePay merchant credentials are not configured.");
        }

        if (request.Amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Payment amount must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(request.TxnRef)
            || request.TxnRef.Length > MaximumInvoiceLength
            || !InvoiceNumberRegex().IsMatch(request.TxnRef))
        {
            throw new ArgumentException("Order invoice number must match ^[a-zA-Z0-9_-]{1,100}$.", nameof(request));
        }

        if (string.IsNullOrWhiteSpace(request.OrderInfo))
        {
            throw new ArgumentException("Order description must be non-empty.", nameof(request));
        }

        var returnBase = options.ReturnBaseUrl.TrimEnd('/');
        var bookingId = request.BookingId.ToString("D");

        var orderedFields = new List<KeyValuePair<string, string>>(12)
        {
            new("merchant", options.MerchantId),
            new("currency", CurrencyCode),
            new("order_amount", request.Amount.ToString(CultureInfo.InvariantCulture)),
            new("operation", PurchaseOperation),
            new("order_description", request.OrderInfo)
        };

        if (!string.IsNullOrWhiteSpace(options.PaymentMethod))
        {
            orderedFields.Add(new("payment_method", options.PaymentMethod));
        }

        orderedFields.Add(new("order_invoice_number", request.TxnRef));

        if (request.CustomerId != Guid.Empty)
        {
            orderedFields.Add(new("customer_id", request.CustomerId.ToString("N")));
        }

        orderedFields.Add(new("success_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=success"));
        orderedFields.Add(new("error_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=error"));
        orderedFields.Add(new("cancel_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=cancel"));

        var signature = SignFields(orderedFields);

        var formFields = new Dictionary<string, string>(orderedFields.Count + 1, StringComparer.Ordinal);
        foreach (var (key, value) in orderedFields)
        {
            formFields[key] = value;
        }

        formFields["signature"] = signature;

        return new PaymentCheckoutPayload(new Uri(options.CheckoutUrl, UriKind.Absolute), formFields);
    }

    public bool TryVerifyIpn(
        string? providedSecretKey,
        string rawJsonBody,
        out PaymentIpnData data,
        out bool isSecretValid)
    {
        data = null!;
        isSecretValid = false;

        if (!IsConfigured || string.IsNullOrEmpty(providedSecretKey))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(options.SecretKey);
        var providedBytes = Encoding.UTF8.GetBytes(providedSecretKey);
        if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
        {
            return false;
        }

        isSecretValid = true;

        if (string.IsNullOrWhiteSpace(rawJsonBody))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(rawJsonBody);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var notificationType = ReadOptionalString(root, "notification_type");
            if (string.IsNullOrWhiteSpace(notificationType))
            {
                return false;
            }

            if (!root.TryGetProperty("order", out var orderElement)
                || orderElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var txnRef = ReadOptionalString(orderElement, "order_invoice_number");
            if (string.IsNullOrWhiteSpace(txnRef))
            {
                return false;
            }

            var currency = ReadOptionalString(orderElement, "order_currency");
            if (!string.IsNullOrWhiteSpace(currency)
                && !string.Equals(currency, CurrencyCode, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!orderElement.TryGetProperty("order_amount", out var amountElement)
                || !TryParseVndAmount(amountElement, out var amount))
            {
                return false;
            }

            var orderStatus = ReadOptionalString(orderElement, "order_status");

            string? providerTransactionId = null;
            string? transactionStatus = null;
            if (root.TryGetProperty("transaction", out var transactionElement)
                && transactionElement.ValueKind == JsonValueKind.Object)
            {
                providerTransactionId = ReadOptionalString(transactionElement, "id")
                    ?? ReadOptionalString(transactionElement, "transaction_id");
                transactionStatus = ReadOptionalString(transactionElement, "transaction_status");
            }

            data = new PaymentIpnData(
                notificationType,
                txnRef,
                amount,
                orderStatus,
                providerTransactionId,
                transactionStatus);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<PaymentOrderStatus?> GetOrderStatusAsync(
        string txnRef,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(txnRef))
        {
            return null;
        }

        var client = httpClientFactory?.CreateClient(HttpClientName);
        if (client is null)
        {
            return null;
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
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var rawJson = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return null;
            }

            using var document = JsonDocument.Parse(rawJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("data", out var dataElement)
                || dataElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var invoiceNumber = ReadOptionalString(dataElement, "order_invoice_number") ?? trimmedRef;
            if (!dataElement.TryGetProperty("order_amount", out var amountElement)
                || !TryParseVndAmount(amountElement, out var amount))
            {
                return null;
            }

            var orderStatus = ReadOptionalString(dataElement, "order_status");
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

                    var txId = ReadOptionalString(tx, "id") ?? ReadOptionalString(tx, "transaction_id");
                    if (string.IsNullOrWhiteSpace(txId))
                    {
                        continue;
                    }

                    firstTransactionId ??= txId;
                    var txStatus = ReadOptionalString(tx, "transaction_status");
                    if (string.Equals(txStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
                    {
                        firstTransactionId = txId;
                        break;
                    }
                }
            }

            var providerTransactionId = firstTransactionId
                ?? ReadOptionalString(dataElement, "order_id")
                ?? ReadOptionalString(dataElement, "id");

            return new PaymentOrderStatus(invoiceNumber, amount, isCaptured, providerTransactionId);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    public string SignFields(IEnumerable<KeyValuePair<string, string>> fields)
    {
        var signingString = string.Join(
            ",",
            fields
                .Where(pair => IsSignedField(pair.Key))
                .Select(pair => $"{pair.Key}={pair.Value}"));

        var keyBytes = Encoding.UTF8.GetBytes(options.SecretKey);
        var messageBytes = Encoding.UTF8.GetBytes(signingString);
        return Convert.ToBase64String(HMACSHA256.HashData(keyBytes, messageBytes));
    }

    private static bool IsSignedField(string key)
        => AllowedSignedFields.Contains(key) || key.StartsWith("agreement_", StringComparison.Ordinal);

    private static string? ReadOptionalString(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool TryParseVndAmount(JsonElement element, out long amount)
    {
        amount = 0;
        decimal parsed;

        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var raw = element.GetString();
                if (string.IsNullOrWhiteSpace(raw)
                    || !decimal.TryParse(
                        raw,
                        NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture,
                        out parsed))
                {
                    return false;
                }

                break;

            case JsonValueKind.Number:
                if (!element.TryGetDecimal(out parsed))
                {
                    return false;
                }

                break;

            default:
                return false;
        }

        if (parsed <= 0m || parsed > long.MaxValue || decimal.Truncate(parsed) != parsed)
        {
            return false;
        }

        amount = (long)parsed;
        return true;
    }

    [GeneratedRegex("^[a-zA-Z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex InvoiceNumberRegex();
}
