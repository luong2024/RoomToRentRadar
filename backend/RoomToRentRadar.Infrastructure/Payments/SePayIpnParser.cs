using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Infrastructure.Payments;

/// <summary>
/// Verifies SePay IPN <c>X-Secret-Key</c> headers strictly against <see cref="SePayOptions.IpnSecretKey"/>
/// in constant time and parses SePay IPN webhook JSON payloads.
/// </summary>
internal sealed class SePayIpnParser(SePayOptions options)
{
    private const string CurrencyCode = "VND";

    public bool IsIpnConfigured => options.IsIpnConfigured;

    public bool TryVerifySecretKey(string? providedSecretKey)
    {
        if (!options.IsIpnConfigured || string.IsNullOrEmpty(providedSecretKey))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(options.IpnSecretKey);
        var providedBytes = Encoding.UTF8.GetBytes(providedSecretKey);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    public bool TryVerifyIpn(
        string? providedSecretKey,
        string rawJsonBody,
        out PaymentIpnData data,
        out bool isSecretValid)
    {
        data = null!;
        isSecretValid = TryVerifySecretKey(providedSecretKey);
        if (!isSecretValid || string.IsNullOrWhiteSpace(rawJsonBody))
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

            var notificationType = SePayJsonHelpers.ReadOptionalString(root, "notification_type");
            if (string.IsNullOrWhiteSpace(notificationType))
            {
                return false;
            }

            if (!root.TryGetProperty("order", out var orderElement)
                || orderElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var txnRef = SePayJsonHelpers.ReadOptionalString(orderElement, "order_invoice_number");
            if (string.IsNullOrWhiteSpace(txnRef))
            {
                return false;
            }

            var currency = SePayJsonHelpers.ReadOptionalString(orderElement, "order_currency");
            if (!string.IsNullOrWhiteSpace(currency)
                && !string.Equals(currency, CurrencyCode, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!orderElement.TryGetProperty("order_amount", out var amountElement)
                || !SePayJsonHelpers.TryParseVndAmount(amountElement, out var amount))
            {
                return false;
            }

            var orderStatus = SePayJsonHelpers.ReadOptionalString(orderElement, "order_status");

            string? providerTransactionId = null;
            string? transactionStatus = null;
            if (root.TryGetProperty("transaction", out var transactionElement)
                && transactionElement.ValueKind == JsonValueKind.Object)
            {
                providerTransactionId = SePayJsonHelpers.ReadOptionalString(transactionElement, "id")
                    ?? SePayJsonHelpers.ReadOptionalString(transactionElement, "transaction_id");
                transactionStatus = SePayJsonHelpers.ReadOptionalString(transactionElement, "transaction_status");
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
}
