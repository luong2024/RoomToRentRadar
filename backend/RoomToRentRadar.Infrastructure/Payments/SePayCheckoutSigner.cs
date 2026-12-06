using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Infrastructure.Payments;

/// <summary>
/// Builds and signs SePay checkout initialization form fields using SePay's canonical
/// <c>signedFields</c> order: <c>order_amount, merchant, currency, operation,
/// order_description, order_invoice_number, customer_id, payment_method,
/// success_url, error_url, cancel_url</c>.
/// </summary>
internal sealed partial class SePayCheckoutSigner(SePayOptions options)
{
    private const string CurrencyCode = "VND";
    private const string PurchaseOperation = "PURCHASE";
    private const int MaximumInvoiceLength = 100;

    public PaymentCheckoutPayload BuildCheckout(PaymentRequest request)
    {
        if (!options.IsConfigured)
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

        var orderedFields = new List<KeyValuePair<string, string>>(11)
        {
            new("order_amount", request.Amount.ToString(CultureInfo.InvariantCulture)),
            new("merchant", options.MerchantId),
            new("currency", CurrencyCode),
            new("operation", PurchaseOperation),
            new("order_description", request.OrderInfo),
            new("order_invoice_number", request.TxnRef)
        };

        if (request.CustomerId != Guid.Empty)
        {
            orderedFields.Add(new("customer_id", request.CustomerId.ToString("N")));
        }

        if (!string.IsNullOrWhiteSpace(options.PaymentMethod))
        {
            orderedFields.Add(new("payment_method", options.PaymentMethod));
        }

        orderedFields.Add(new("success_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=success"));
        orderedFields.Add(new("error_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=error"));
        orderedFields.Add(new("cancel_url", $"{returnBase}/api/v1/payments/sepay/return?booking_id={bookingId}&result=cancel"));

        var signature = Sign(orderedFields);

        var formFields = new Dictionary<string, string>(orderedFields.Count + 1, StringComparer.Ordinal);
        foreach (var (key, value) in orderedFields)
        {
            formFields[key] = value;
        }

        formFields["signature"] = signature;

        return new PaymentCheckoutPayload(new Uri(options.CheckoutUrl, UriKind.Absolute), formFields);
    }

    private string Sign(IReadOnlyList<KeyValuePair<string, string>> orderedFields)
    {
        var signingString = string.Join(",", orderedFields.Select(pair => $"{pair.Key}={pair.Value}"));
        var keyBytes = Encoding.UTF8.GetBytes(options.SecretKey);
        var messageBytes = Encoding.UTF8.GetBytes(signingString);
        return Convert.ToBase64String(HMACSHA256.HashData(keyBytes, messageBytes));
    }

    [GeneratedRegex("^[a-zA-Z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex InvoiceNumberRegex();
}
