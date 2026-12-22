using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

internal static class SepayIpnParser
{
    private const string NotificationTypeField = "notification_type";
    private const string OrderField = "order";
    private const string TransactionField = "transaction";
    private const string OrderInvoiceNumberField = "order_invoice_number";
    private const string OrderAmountField = "order_amount";
    private const string OrderCurrencyField = "order_currency";
    private const string OrderStatusField = "order_status";
    private const string TransactionIdField = "transaction_id";
    private const string TransactionStatusField = "transaction_status";
    private const string TransactionAmountField = "transaction_amount";
    private const string TransactionCurrencyField = "transaction_currency";

    public static PaymentWebhookAuthResult AuthenticateAndNormalize(
        ReadOnlySpan<byte> rawBodyUtf8,
        string? secretKeyHeader,
        string? configuredSecretKey)
    {
        var payloadSha256 = ComputeSha256Hex(rawBodyUtf8);
        if (!SecretsMatch(secretKeyHeader, configuredSecretKey))
        {
            return PaymentWebhookAuthResult.Rejected(payloadSha256);
        }

        try
        {
            using var document = JsonDocument.Parse(rawBodyUtf8.ToArray());
            return NormalizeDocument(document.RootElement, payloadSha256);
        }
        catch (JsonException)
        {
            return PaymentWebhookAuthResult.Malformed(payloadSha256);
        }
    }

    private static PaymentWebhookAuthResult NormalizeDocument(
        JsonElement root,
        string payloadSha256)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !TryGetObject(root, OrderField, out var order) ||
            !TryGetObject(root, TransactionField, out var transaction))
        {
            return PaymentWebhookAuthResult.Malformed(payloadSha256);
        }

        var notificationType = ReadRequiredString(root, NotificationTypeField);
        var invoiceNumber = ReadRequiredString(order, OrderInvoiceNumberField);
        var orderAmount = ReadRequiredString(order, OrderAmountField);
        var orderCurrency = ReadRequiredString(order, OrderCurrencyField);
        var orderStatus = ReadRequiredString(order, OrderStatusField);
        var transactionId = ReadRequiredString(transaction, TransactionIdField);
        var transactionStatus = ReadRequiredString(transaction, TransactionStatusField);
        var transactionAmount = ReadRequiredString(transaction, TransactionAmountField);
        var transactionCurrency = ReadRequiredString(transaction, TransactionCurrencyField);

        if (notificationType is null ||
            invoiceNumber is null ||
            orderAmount is null ||
            orderCurrency is null ||
            orderStatus is null ||
            transactionId is null ||
            transactionStatus is null ||
            transactionAmount is null ||
            transactionCurrency is null)
        {
            return PaymentWebhookAuthResult.Malformed(payloadSha256);
        }

        var notificationId = ComputeNotificationId(notificationType, invoiceNumber, transactionId);
        var normalized = new SepayIpnRequest(
            notificationId,
            notificationType,
            new SepayIpnOrderDto(
                invoiceNumber,
                SepayVndAmount.Normalize(orderAmount),
                orderCurrency,
                orderStatus),
            new SepayIpnTransactionDto(
                transactionId,
                transactionStatus,
                SepayVndAmount.Normalize(transactionAmount),
                transactionCurrency));

        return PaymentWebhookAuthResult.Authenticated(payloadSha256, normalized);
    }

    private static bool SecretsMatch(string? secretKeyHeader, string? configuredSecretKey)
    {
        if (string.IsNullOrWhiteSpace(configuredSecretKey) || string.IsNullOrEmpty(secretKeyHeader))
        {
            return false;
        }

        var headerHash = SHA256.HashData(Encoding.UTF8.GetBytes(secretKeyHeader));
        var configuredHash = SHA256.HashData(Encoding.UTF8.GetBytes(configuredSecretKey));
        return CryptographicOperations.FixedTimeEquals(headerHash, configuredHash);
    }

    private static string ComputeNotificationId(string notificationType, string invoiceNumber, string transactionId) =>
        ComputeSha256Hex(Encoding.UTF8.GetBytes($"{notificationType}\n{invoiceNumber}\n{transactionId}"));

    private static string ComputeSha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static bool TryGetObject(JsonElement parent, string propertyName, out JsonElement value)
    {
        if (parent.TryGetProperty(propertyName, out value) && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? ReadRequiredString(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var element) ||
            element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var trimmed = element.GetString()?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
