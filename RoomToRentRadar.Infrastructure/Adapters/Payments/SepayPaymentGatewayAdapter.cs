using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Payments;

public sealed class SepayPaymentGatewayAdapter : IPaymentProviderPort
{
    private const string OperationPurchase = "PURCHASE";
    private const string OrderStatusCaptured = "CAPTURED";
    private const string OrderStatusCancelled = "CANCELLED";
    private const string OrderStatusAuthenticationNotNeeded = "AUTHENTICATION_NOT_NEEDED";
    private const string TransactionStatusApproved = "APPROVED";
    private const string TransactionTypePayment = "PAYMENT";
    private const string OrderCancelledFailureCode = "ORDER_CANCELLED";
    private const string SignatureField = "signature";

    private static readonly string[] SignedFieldOrder =
    [
        "order_amount",
        "merchant",
        "currency",
        "operation",
        "order_description",
        "order_invoice_number",
        "customer_id",
        "payment_method",
        "success_url",
        "error_url",
        "cancel_url"
    ];

    private readonly HttpClient _httpClient;
    private readonly PaymentSettings _settings;

    public SepayPaymentGatewayAdapter(HttpClient httpClient, PaymentSettings settings)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(settings);

        _httpClient = httpClient;
        _settings = settings;
    }

    public PaymentProvider Provider => PaymentProvider.SepayGateway;

    public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateCheckoutRequest(request);

        var providerOrderRef = request.ProviderOrderRef.Trim();
        var returnUrl = request.ReturnUrl.AbsoluteUri;
        var fields = new Dictionary<string, string>
        {
            ["order_amount"] = request.AmountVnd.ToString(CultureInfo.InvariantCulture),
            ["merchant"] = _settings.MerchantId.Trim(),
            ["currency"] = request.Currency.ToString(),
            ["operation"] = OperationPurchase,
            ["order_description"] = $"RoomToRentRadar room deposit {providerOrderRef}",
            ["order_invoice_number"] = providerOrderRef,
            ["success_url"] = returnUrl,
            ["error_url"] = returnUrl,
            ["cancel_url"] = returnUrl
        };
        fields[SignatureField] = ComputeSignature(fields, _settings.CheckoutSecretKey);

        var formActionUrl = new Uri(_settings.CheckoutInitUrl.Trim(), UriKind.Absolute);
        var formActionOrigin = formActionUrl.GetLeftPart(UriPartial.Authority);
        return new PaymentSignedCheckoutForm(formActionUrl, formActionOrigin, fields);
    }

    public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
        ReadOnlySpan<byte> rawBodyUtf8,
        string? secretKeyHeader) =>
        SepayIpnParser.AuthenticateAndNormalize(rawBodyUtf8, secretKeyHeader, _settings.IpnSecretKey);

    public async Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
        string providerOrderRef,
        CancellationToken ct = default)
    {
        var trimmedRef = providerOrderRef?.Trim() ?? string.Empty;
        if (trimmedRef.Length == 0)
        {
            throw new ArgumentException("Provider order reference is required.", nameof(providerOrderRef));
        }

        var requestUri =
            $"{_settings.OrderApiBaseUrl.Trim().TrimEnd('/')}/v1/order/detail/{Uri.EscapeDataString(trimmedRef)}";
        var basicCredentials = Convert.ToBase64String(
            Encoding.UTF8.GetBytes($"{_settings.MerchantId.Trim()}:{_settings.CheckoutSecretKey}"));

        string responseBody;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", basicCredentials);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return CreateNotFoundResult(trimmedRef);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new PaymentProviderUnavailableException(
                    $"SePay order lookup returned HTTP {(int)response.StatusCode}.");
            }

            responseBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PaymentProviderUnavailableException(
                "The payment provider order lookup timed out.", ex);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                "The payment provider order lookup was canceled.", ex, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new PaymentProviderUnavailableException(
                "The payment provider order lookup failed.", ex);
        }
        catch (IOException ex)
        {
            throw new PaymentProviderUnavailableException(
                "The payment provider order lookup response could not be read.", ex);
        }

        var orderDetail = ParseOrderDetail(responseBody);
        return MapOrderDetail(trimmedRef, orderDetail);
    }

    private static void ValidateCheckoutRequest(PaymentCheckoutFormBuildRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.PaymentOrderId))
        {
            throw InvalidCheckoutRequest("Payment order id is required.");
        }

        if (request.AmountVnd <= 0)
        {
            throw InvalidCheckoutRequest("Payment amount must be greater than zero.");
        }

        if (request.Currency != PaymentCurrency.VND)
        {
            throw InvalidCheckoutRequest("Only VND currency is supported.");
        }

        if (request.AttemptNumber <= 0)
        {
            throw InvalidCheckoutRequest("Payment attempt number must be positive.");
        }

        if (string.IsNullOrWhiteSpace(request.ProviderOrderRef))
        {
            throw InvalidCheckoutRequest("Provider order reference is required.");
        }

        if (request.ReturnUrl is null ||
            !request.ReturnUrl.IsAbsoluteUri ||
            !string.Equals(request.ReturnUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw InvalidCheckoutRequest("Return URL must be an absolute HTTPS URL.");
        }
    }

    private static DomainValidationException InvalidCheckoutRequest(string message) =>
        new(message, ProblemCodes.ValidationFailed);

    private static string ComputeSignature(IReadOnlyDictionary<string, string> fields, string secretKey)
    {
        var canonicalFields = new List<string>();
        foreach (var fieldName in SignedFieldOrder)
        {
            if (!fields.TryGetValue(fieldName, out var value) ||
                string.IsNullOrEmpty(value) ||
                string.Equals(value, "0", StringComparison.Ordinal))
            {
                continue;
            }

            canonicalFields.Add($"{fieldName}={value}");
        }

        var canonicalString = string.Join(',', canonicalFields);
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secretKey));
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(canonicalString)));
    }

    private static ParsedOrderDetail ParseOrderDetail(string responseBody)
    {
        try
        {
            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !TryGetObject(root, "data", out var data))
            {
                throw CreateMalformedResponseException();
            }

            var orderInvoiceNumber = ReadRequiredString(data, "order_invoice_number");
            var orderStatus = ReadRequiredString(data, "order_status");
            if (orderInvoiceNumber is null || orderStatus is null)
            {
                throw CreateMalformedResponseException();
            }

            if (!TryReadOptionalString(data, "order_amount", out var orderAmount) ||
                !TryReadOptionalString(data, "order_currency", out var orderCurrency) ||
                !TryReadOptionalString(data, "order_id", out var orderId))
            {
                throw CreateMalformedResponseException();
            }

            var transactions = ParseTransactions(data);
            return new ParsedOrderDetail(
                orderInvoiceNumber,
                orderStatus,
                orderAmount,
                orderCurrency,
                orderId,
                transactions);
        }
        catch (JsonException)
        {
            throw CreateMalformedResponseException();
        }
    }

    private static IReadOnlyList<ParsedTransaction> ParseTransactions(JsonElement data)
    {
        if (!data.TryGetProperty("transactions", out var transactionsElement) ||
            transactionsElement.ValueKind == JsonValueKind.Null)
        {
            return Array.Empty<ParsedTransaction>();
        }

        if (transactionsElement.ValueKind != JsonValueKind.Array)
        {
            throw CreateMalformedResponseException();
        }

        var transactions = new List<ParsedTransaction>();
        foreach (var item in transactionsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw CreateMalformedResponseException();
            }

            var transactionStatus = ReadRequiredString(item, "transaction_status");
            if (transactionStatus is null ||
                !TryReadOptionalString(item, "transaction_id", out var transactionId) ||
                !TryReadOptionalString(item, "id", out var transactionInternalId) ||
                !TryReadOptionalString(item, "transaction_type", out var transactionType) ||
                !TryReadOptionalString(item, "transaction_amount", out var transactionAmount) ||
                !TryReadOptionalString(item, "transaction_currency", out var transactionCurrency))
            {
                throw CreateMalformedResponseException();
            }

            transactions.Add(new ParsedTransaction(
                transactionInternalId,
                transactionId,
                transactionType,
                transactionAmount,
                transactionCurrency,
                transactionStatus));
        }

        return transactions;
    }

    private static PaymentProviderOrderLookupResult MapOrderDetail(
        string providerOrderRef,
        ParsedOrderDetail orderDetail)
    {
        if (!string.Equals(orderDetail.OrderInvoiceNumber, providerOrderRef, StringComparison.Ordinal))
        {
            return CreateContradictoryResult(providerOrderRef, orderDetail);
        }

        var approvedTransactions = orderDetail.Transactions
            .Where(IsApproved)
            .ToList();

        if (string.Equals(orderDetail.OrderStatus, OrderStatusCaptured, StringComparison.OrdinalIgnoreCase))
        {
            return MapCapturedResult(providerOrderRef, orderDetail, approvedTransactions);
        }

        if (string.Equals(orderDetail.OrderStatus, OrderStatusCancelled, StringComparison.OrdinalIgnoreCase))
        {
            return approvedTransactions.Count > 0
                ? CreateContradictoryResult(providerOrderRef, orderDetail)
                : CreateNonCapturedResult(
                    PaymentProviderLookupOutcome.TerminalAttemptFailed,
                    providerOrderRef,
                    orderDetail,
                    OrderCancelledFailureCode);
        }

        if (string.Equals(
                orderDetail.OrderStatus,
                OrderStatusAuthenticationNotNeeded,
                StringComparison.OrdinalIgnoreCase))
        {
            return approvedTransactions.Count > 0
                ? CreateContradictoryResult(providerOrderRef, orderDetail)
                : CreateNonCapturedResult(
                    PaymentProviderLookupOutcome.Pending,
                    providerOrderRef,
                    orderDetail,
                    normalizedFailureCode: null);
        }

        throw new PaymentProviderUnavailableException(
            "SePay order lookup returned an unsupported order status.");
    }

    private static PaymentProviderOrderLookupResult MapCapturedResult(
        string providerOrderRef,
        ParsedOrderDetail orderDetail,
        IReadOnlyList<ParsedTransaction> approvedTransactions)
    {
        if (approvedTransactions.Count != 1)
        {
            return CreateContradictoryResult(providerOrderRef, orderDetail);
        }

        var transaction = approvedTransactions[0];
        var transactionRef = FirstNonEmpty(transaction.TransactionId, transaction.Id);
        var isPaymentTransaction = string.IsNullOrEmpty(transaction.TransactionType) ||
            string.Equals(transaction.TransactionType, TransactionTypePayment, StringComparison.OrdinalIgnoreCase);
        var hasOrderAmount = SepayVndAmount.TryParse(orderDetail.OrderAmount, out var orderAmount);
        var hasTransactionAmount = SepayVndAmount.TryParse(transaction.TransactionAmount, out var transactionAmount);
        var currenciesMatch = !string.IsNullOrEmpty(orderDetail.OrderCurrency) &&
            !string.IsNullOrEmpty(transaction.TransactionCurrency) &&
            string.Equals(orderDetail.OrderCurrency, transaction.TransactionCurrency, StringComparison.OrdinalIgnoreCase);

        if (!isPaymentTransaction ||
            string.IsNullOrEmpty(transactionRef) ||
            !hasOrderAmount ||
            !hasTransactionAmount ||
            orderAmount != transactionAmount ||
            !currenciesMatch)
        {
            return CreateContradictoryResult(providerOrderRef, orderDetail);
        }

        return new PaymentProviderOrderLookupResult(
            PaymentProviderLookupOutcome.Captured,
            providerOrderRef,
            ProviderOrderStatus: orderDetail.OrderStatus,
            ProviderTransactionStatus: transaction.TransactionStatus,
            ProviderInternalOrderId: orderDetail.OrderId,
            ProviderTransactionRef: transactionRef,
            ReportedAmountRaw: SepayVndAmount.Normalize(orderDetail.OrderAmount!),
            ReportedCurrency: orderDetail.OrderCurrency,
            NormalizedFailureCode: null);
    }

    private static PaymentProviderOrderLookupResult CreateNonCapturedResult(
        PaymentProviderLookupOutcome outcome,
        string providerOrderRef,
        ParsedOrderDetail orderDetail,
        string? normalizedFailureCode)
    {
        string? transactionStatus = null;
        string? transactionRef = null;
        if (orderDetail.Transactions.Count == 1)
        {
            var transaction = orderDetail.Transactions[0];
            transactionStatus = transaction.TransactionStatus;
            transactionRef = FirstNonEmpty(transaction.TransactionId, transaction.Id);
        }

        return new PaymentProviderOrderLookupResult(
            outcome,
            providerOrderRef,
            ProviderOrderStatus: orderDetail.OrderStatus,
            ProviderTransactionStatus: transactionStatus,
            ProviderInternalOrderId: orderDetail.OrderId,
            ProviderTransactionRef: transactionRef,
            ReportedAmountRaw: NormalizeOptionalAmount(orderDetail.OrderAmount),
            ReportedCurrency: orderDetail.OrderCurrency,
            NormalizedFailureCode: normalizedFailureCode);
    }

    private static PaymentProviderOrderLookupResult CreateContradictoryResult(
        string providerOrderRef,
        ParsedOrderDetail orderDetail) =>
        new(
            PaymentProviderLookupOutcome.Contradictory,
            providerOrderRef,
            ProviderOrderStatus: orderDetail.OrderStatus,
            ProviderTransactionStatus: null,
            ProviderInternalOrderId: orderDetail.OrderId,
            ProviderTransactionRef: null,
            ReportedAmountRaw: NormalizeOptionalAmount(orderDetail.OrderAmount),
            ReportedCurrency: orderDetail.OrderCurrency,
            NormalizedFailureCode: null);

    private static PaymentProviderOrderLookupResult CreateNotFoundResult(string providerOrderRef) =>
        new(
            PaymentProviderLookupOutcome.NotFoundAtProvider,
            providerOrderRef,
            ProviderOrderStatus: null,
            ProviderTransactionStatus: null,
            ProviderInternalOrderId: null,
            ProviderTransactionRef: null,
            ReportedAmountRaw: null,
            ReportedCurrency: null,
            NormalizedFailureCode: null);

    private static bool IsApproved(ParsedTransaction transaction) =>
        string.Equals(transaction.TransactionStatus, TransactionStatusApproved, StringComparison.OrdinalIgnoreCase);

    private static string? FirstNonEmpty(string? first, string? second)
    {
        if (!string.IsNullOrEmpty(first))
        {
            return first;
        }

        return string.IsNullOrEmpty(second) ? null : second;
    }

    private static string? NormalizeOptionalAmount(string? amount) =>
        string.IsNullOrEmpty(amount) ? null : SepayVndAmount.Normalize(amount);

    private static PaymentProviderUnavailableException CreateMalformedResponseException() =>
        new("The payment provider returned a malformed order detail response.");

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

    private static bool TryReadOptionalString(JsonElement parent, string propertyName, out string? value)
    {
        value = null;
        if (!parent.TryGetProperty(propertyName, out var element) ||
            element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var trimmed = element.GetString()?.Trim();
        value = string.IsNullOrEmpty(trimmed) ? null : trimmed;
        return true;
    }

    private sealed record ParsedOrderDetail(
        string OrderInvoiceNumber,
        string OrderStatus,
        string? OrderAmount,
        string? OrderCurrency,
        string? OrderId,
        IReadOnlyList<ParsedTransaction> Transactions);

    private sealed record ParsedTransaction(
        string? Id,
        string? TransactionId,
        string? TransactionType,
        string? TransactionAmount,
        string? TransactionCurrency,
        string TransactionStatus);
}
