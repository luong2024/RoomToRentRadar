using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Adapters.Outbound.Payments;

/// <summary>
/// Outbound Hexagonal adapter for MoMo Payment Gateway Sandbox API v2 (captureWallet).
/// Follows official MoMo v2 canonical HMAC-SHA256 signing, IPN verification, and query status rules,
/// while strictly preventing Production endpoints, TLS bypass, or secret leakage in logs.
/// </summary>
public sealed class MoMoSandboxPaymentGateway : IDepositPaymentGateway
{
    public const string CaptureWalletRequestType = "captureWallet";
    private const string DefaultCurrency = "VND";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _httpClient;
    private readonly DepositPaymentOptions _options;
    private readonly ILogger<MoMoSandboxPaymentGateway> _logger;

    public bool IsEnabled => _options.Enabled;

    public string ProviderName => DepositPaymentOptions.MoMoProvider;

    public string Environment => DepositTransaction.SandboxEnvironment;

    public decimal MinAmountVnd => _options.MinAmountVnd;

    public decimal MaxAmountVnd => _options.MaxAmountVnd;

    public TimeSpan TransactionTtl => TimeSpan.FromMinutes(_options.TransactionTtlMinutes);

    public MoMoSandboxPaymentGateway(
        HttpClient httpClient,
        IOptions<DepositPaymentOptions> options,
        ILogger<MoMoSandboxPaymentGateway> logger)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<GatewayCreatePaymentResult> CreatePaymentAsync(
        GatewayCreatePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureSandboxConfiguredAndSafe(_options.CreatePaymentUrl);

        if (!string.Equals(request.Currency, DefaultCurrency, StringComparison.OrdinalIgnoreCase))
        {
            throw new DepositValidationException("invalid_currency", "MoMo Sandbox only supports VND currency.", "currency");
        }

        if (request.AmountVnd <= 0m || decimal.Truncate(request.AmountVnd) != request.AmountVnd)
        {
            throw new DepositValidationException("invalid_deposit_amount", "MoMo Sandbox requires a positive whole VND amount.", "amount");
        }

        var amountVnd = decimal.ToInt64(request.AmountVnd);
        var orderId = request.TransactionCode.Trim();
        var requestId = orderId;
        var extraData = string.Empty;
        var orderInfo = SanitizeOrderInfo(request.OrderInfo);
        var redirectUrl = _options.RedirectUrl.Trim();
        var ipnUrl = _options.IpnUrl.Trim();
        var lang = string.IsNullOrWhiteSpace(_options.Language) ? "en" : _options.Language.Trim();

        var rawSignature = BuildCreateRawSignature(
            accessKey: _options.AccessKey,
            amount: amountVnd,
            extraData: extraData,
            ipnUrl: ipnUrl,
            orderId: orderId,
            orderInfo: orderInfo,
            partnerCode: _options.PartnerCode,
            redirectUrl: redirectUrl,
            requestId: requestId,
            requestType: CaptureWalletRequestType);

        var signature = ComputeHmacSha256Hex(rawSignature, _options.SecretKey);

        var payload = new MoMoCreateRequest(
            PartnerCode: _options.PartnerCode,
            RequestId: requestId,
            Amount: amountVnd,
            OrderId: orderId,
            OrderInfo: orderInfo,
            RedirectUrl: redirectUrl,
            IpnUrl: ipnUrl,
            Lang: lang,
            RequestType: CaptureWalletRequestType,
            AutoCapture: true,
            ExtraData: extraData,
            Signature: signature);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.GatewayTimeoutSeconds));

        try
        {
            using var httpResponse = await _httpClient.PostAsJsonAsync(
                _options.CreatePaymentUrl,
                payload,
                SerializerOptions,
                timeoutCts.Token);

            var responseText = await httpResponse.Content.ReadAsStringAsync(timeoutCts.Token);
            if ((int)httpResponse.StatusCode >= 500)
            {
                _logger.LogWarning(
                    "MoMo Sandbox create payment returned server error HTTP {StatusCode} for transaction {TransactionCode}.",
                    (int)httpResponse.StatusCode,
                    orderId);
                return new GatewayCreatePaymentResult(
                    GatewayCreateOutcome.UncertainOrTimeout,
                    orderId,
                    null,
                    ((int)httpResponse.StatusCode).ToString(CultureInfo.InvariantCulture),
                    "Payment gateway returned a transient server error.",
                    "gateway_http_5xx");
            }

            JsonDocument responseDoc;
            try
            {
                responseDoc = JsonDocument.Parse(responseText);
            }
            catch (JsonException)
            {
                _logger.LogWarning(
                    "MoMo Sandbox create payment returned malformed JSON for transaction {TransactionCode}.",
                    orderId);
                return new GatewayCreatePaymentResult(
                    GatewayCreateOutcome.UncertainOrTimeout,
                    orderId,
                    null,
                    null,
                    "Payment gateway returned an unreadable response.",
                    "gateway_invalid_response");
            }

            using (responseDoc)
            {
                if (responseDoc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.UncertainOrTimeout,
                        orderId,
                        null,
                        null,
                        "Payment gateway returned an empty or non-object response.",
                        "gateway_empty_response");
                }

                var root = responseDoc.RootElement;
                if (!TryGetRequiredInt32(root, "resultCode", out var resultCode))
                {
                    _logger.LogWarning(
                        "MoMo Sandbox create payment response was missing required resultCode for transaction {TransactionCode}.",
                        orderId);
                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.UncertainOrTimeout,
                        orderId,
                        null,
                        null,
                        "Payment gateway response is missing required resultCode.",
                        "gateway_incomplete_response");
                }

                var responsePartnerCode = GetOptionalString(root, "partnerCode");
                var responseOrderId = GetOptionalString(root, "orderId");
                var responseRequestId = GetOptionalString(root, "requestId");
                var responseMessage = GetOptionalString(root, "message");
                var responsePayUrl = GetOptionalString(root, "payUrl");
                var codeText = resultCode.ToString(CultureInfo.InvariantCulture);

                if (!string.IsNullOrWhiteSpace(responsePartnerCode) &&
                    !string.Equals(responsePartnerCode, _options.PartnerCode, StringComparison.Ordinal))
                {
                    _logger.LogError(
                        "MoMo Sandbox create response partnerCode mismatch for transaction {TransactionCode}.",
                        orderId);
                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.UncertainOrTimeout,
                        orderId,
                        null,
                        codeText,
                        "Gateway response failed partner verification.",
                        "gateway_partner_mismatch");
                }

                if ((!string.IsNullOrWhiteSpace(responseOrderId) &&
                     !string.Equals(responseOrderId, orderId, StringComparison.Ordinal)) ||
                    (!string.IsNullOrWhiteSpace(responseRequestId) &&
                     !string.Equals(responseRequestId, requestId, StringComparison.Ordinal)))
                {
                    _logger.LogError(
                        "MoMo Sandbox create response orderId/requestId mismatch for transaction {TransactionCode}.",
                        orderId);
                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.UncertainOrTimeout,
                        orderId,
                        null,
                        codeText,
                        "Gateway create response failed order/request verification.",
                        "gateway_response_mismatch");
                }

                if (resultCode == 0)
                {
                    if (!httpResponse.IsSuccessStatusCode ||
                        !string.Equals(responsePartnerCode, _options.PartnerCode, StringComparison.Ordinal) ||
                        !string.Equals(responseOrderId, orderId, StringComparison.Ordinal) ||
                        !string.Equals(responseRequestId, requestId, StringComparison.Ordinal))
                    {
                        _logger.LogWarning(
                            "MoMo Sandbox create returned resultCode 0 with incomplete or mismatched verification fields for transaction {TransactionCode}.",
                            orderId);
                        return new GatewayCreatePaymentResult(
                            GatewayCreateOutcome.UncertainOrTimeout,
                            orderId,
                            null,
                            codeText,
                            responseMessage ?? "Gateway create response failed required field verification.",
                            "gateway_incomplete_response");
                    }

                    if (!IsValidHttpsPayUrl(responsePayUrl))
                    {
                        _logger.LogWarning(
                            "MoMo Sandbox create returned resultCode 0 without a valid HTTPS payUrl for transaction {TransactionCode}; deferring to reconciliation.",
                            orderId);
                        return new GatewayCreatePaymentResult(
                            GatewayCreateOutcome.UncertainOrTimeout,
                            orderId,
                            null,
                            codeText,
                            responseMessage ?? "Gateway accepted creation without a valid HTTPS payment URL; transaction requires reconciliation.",
                            "gateway_missing_pay_url");
                    }

                    _logger.LogInformation(
                        "MoMo Sandbox created deposit payment for transaction {TransactionCode} with resultCode {ResultCode}.",
                        orderId,
                        resultCode);
                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.Created,
                        orderId,
                        responsePayUrl!.Trim(),
                        codeText,
                        responseMessage,
                        PaymentQrPayload: GetOptionalString(root, "qrCodeUrl"));
                }

                if (IsDefiniteCreateRejectionCode(resultCode))
                {
                    _logger.LogWarning(
                        "MoMo Sandbox definitely rejected deposit creation for transaction {TransactionCode} with resultCode {ResultCode}.",
                        orderId,
                        resultCode);

                    return new GatewayCreatePaymentResult(
                        GatewayCreateOutcome.DefiniteRejection,
                        orderId,
                        null,
                        codeText,
                        responseMessage,
                        $"momo_{codeText}");
                }

                _logger.LogWarning(
                    "MoMo Sandbox create returned uncertain or unrecognized resultCode {ResultCode} for transaction {TransactionCode}; deferring to reconciliation.",
                    resultCode,
                    orderId);

                return new GatewayCreatePaymentResult(
                    GatewayCreateOutcome.UncertainOrTimeout,
                    orderId,
                    null,
                    codeText,
                    responseMessage,
                    $"momo_{codeText}");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "MoMo Sandbox create payment timed out after {TimeoutSeconds}s for transaction {TransactionCode}.",
                _options.GatewayTimeoutSeconds,
                orderId);
            return new GatewayCreatePaymentResult(
                GatewayCreateOutcome.UncertainOrTimeout,
                orderId,
                null,
                null,
                "Payment gateway request timed out.",
                "gateway_timeout");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(
                ex,
                "MoMo Sandbox create payment failed with network error for transaction {TransactionCode}.",
                orderId);
            return new GatewayCreatePaymentResult(
                GatewayCreateOutcome.UncertainOrTimeout,
                orderId,
                null,
                null,
                "Payment gateway network request failed.",
                "gateway_network_error");
        }
    }

    public async Task<GatewayQueryTransactionResult> QueryTransactionAsync(
        GatewayQueryTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        EnsureSandboxConfiguredAndSafe(_options.QueryTransactionUrl);

        var orderId = string.IsNullOrWhiteSpace(request.ProviderOrderId)
            ? request.TransactionCode.Trim()
            : request.ProviderOrderId.Trim();
        var queryRequestId = Guid.NewGuid().ToString("N");
        var lang = string.IsNullOrWhiteSpace(_options.Language) ? "en" : _options.Language.Trim();

        var rawSignature = BuildQueryRawSignature(
            accessKey: _options.AccessKey,
            orderId: orderId,
            partnerCode: _options.PartnerCode,
            requestId: queryRequestId);

        var signature = ComputeHmacSha256Hex(rawSignature, _options.SecretKey);

        var payload = new MoMoQueryRequest(
            PartnerCode: _options.PartnerCode,
            RequestId: queryRequestId,
            OrderId: orderId,
            Lang: lang,
            Signature: signature);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.GatewayTimeoutSeconds));

        try
        {
            using var httpResponse = await _httpClient.PostAsJsonAsync(
                _options.QueryTransactionUrl,
                payload,
                SerializerOptions,
                timeoutCts.Token);

            var responseText = await httpResponse.Content.ReadAsStringAsync(timeoutCts.Token);
            if (!httpResponse.IsSuccessStatusCode)
            {
                var statusCode = (int)httpResponse.StatusCode;
                _logger.LogWarning(
                    "MoMo Sandbox query returned non-success HTTP {StatusCode} for transaction {TransactionCode}.",
                    statusCode,
                    orderId);
                return new GatewayQueryTransactionResult(
                    GatewayTransactionState.UncertainOrTimeout,
                    null,
                    null,
                    DefaultCurrency,
                    null,
                    statusCode.ToString(CultureInfo.InvariantCulture),
                    "Payment gateway query returned an unsuccessful HTTP status.",
                    statusCode >= 500 ? "gateway_http_5xx" : "gateway_http_error");
            }

            JsonDocument responseDoc;
            try
            {
                responseDoc = JsonDocument.Parse(responseText);
            }
            catch (JsonException)
            {
                _logger.LogWarning("MoMo Sandbox query returned malformed JSON for transaction {TransactionCode}.", orderId);
                return new GatewayQueryTransactionResult(
                    GatewayTransactionState.UncertainOrTimeout,
                    null,
                    null,
                    DefaultCurrency,
                    null,
                    null,
                    "Payment gateway query returned an unreadable response.",
                    "gateway_invalid_response");
            }

            using (responseDoc)
            {
                if (responseDoc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return new GatewayQueryTransactionResult(
                        GatewayTransactionState.UncertainOrTimeout,
                        null,
                        null,
                        DefaultCurrency,
                        null,
                        null,
                        "Payment gateway query returned an empty or non-object response.",
                        "gateway_empty_response");
                }

                var root = responseDoc.RootElement;
                if (!TryGetRequiredString(root, "partnerCode", out var responsePartnerCode) ||
                    !TryGetRequiredString(root, "orderId", out var responseOrderId) ||
                    !TryGetRequiredString(root, "requestId", out var responseRequestId) ||
                    !TryGetRequiredInt32(root, "resultCode", out var resultCode))
                {
                    _logger.LogWarning(
                        "MoMo Sandbox query response was missing required verification fields (partnerCode, orderId, requestId, or resultCode) for transaction {TransactionCode}.",
                        orderId);
                    return new GatewayQueryTransactionResult(
                        GatewayTransactionState.UncertainOrTimeout,
                        null,
                        null,
                        DefaultCurrency,
                        null,
                        null,
                        "Gateway query response is missing required transaction verification fields.",
                        "gateway_incomplete_response");
                }

                var codeText = resultCode.ToString(CultureInfo.InvariantCulture);

                if (!string.Equals(responsePartnerCode, _options.PartnerCode, StringComparison.Ordinal) ||
                    !string.Equals(responseOrderId, orderId, StringComparison.Ordinal) ||
                    !string.Equals(responseRequestId, queryRequestId, StringComparison.Ordinal))
                {
                    _logger.LogError(
                        "MoMo Sandbox query response failed partner/order/requestId verification for transaction {TransactionCode}.",
                        orderId);
                    return new GatewayQueryTransactionResult(
                        GatewayTransactionState.UncertainOrTimeout,
                        null,
                        null,
                        DefaultCurrency,
                        null,
                        codeText,
                        "Gateway query response failed partner, order, or request verification.",
                        "gateway_response_mismatch");
                }

                var mappedState = MapMoMoResultCode(resultCode);
                var hasTransId = TryGetOptionalInt64(root, "transId", out var rawTransId);
                var hasAmount = TryGetOptionalInt64(root, "amount", out var rawAmount);
                var hasResponseTime = TryGetOptionalInt64(root, "responseTime", out var rawResponseTime);
                var responseMessage = GetOptionalString(root, "message");
                var rawCurrency = GetOptionalString(root, "currency");

                var transId = hasTransId && rawTransId > 0
                    ? rawTransId.ToString(CultureInfo.InvariantCulture)
                    : null;
                var verifiedAmount = hasAmount && rawAmount > 0
                    ? (decimal?)rawAmount
                    : null;
                var currency = string.IsNullOrWhiteSpace(rawCurrency)
                    ? DefaultCurrency
                    : rawCurrency.Trim().ToUpperInvariant();
                var paidAtUtc = hasResponseTime && rawResponseTime > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(rawResponseTime)
                    : (DateTimeOffset?)null;

                if (mappedState == GatewayTransactionState.Succeeded &&
                    (transId is null || !verifiedAmount.HasValue))
                {
                    _logger.LogWarning(
                        "MoMo Sandbox query returned resultCode 0 without complete transId and amount for transaction {TransactionCode}; treating as uncertain.",
                        orderId);
                    return new GatewayQueryTransactionResult(
                        GatewayTransactionState.UncertainOrTimeout,
                        null,
                        null,
                        currency,
                        null,
                        codeText,
                        "Gateway query reported success without complete transaction confirmation fields.",
                        "gateway_incomplete_success_response");
                }

                _logger.LogInformation(
                    "MoMo Sandbox query for transaction {TransactionCode} returned resultCode {ResultCode} mapped to {State}.",
                    orderId,
                    resultCode,
                    mappedState);

                return new GatewayQueryTransactionResult(
                    State: mappedState,
                    ProviderTransactionId: transId,
                    VerifiedAmount: verifiedAmount,
                    VerifiedCurrency: currency,
                    PaidAtUtc: paidAtUtc,
                    ProviderResponseCode: codeText,
                    ProviderResponseMessage: responseMessage,
                    FailureCode: mappedState is GatewayTransactionState.Failed or GatewayTransactionState.Expired or GatewayTransactionState.UncertainOrTimeout
                        ? $"momo_{codeText}"
                        : null,
                    IsAwaitingUserConfirmation: resultCode == 1000);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(
                "MoMo Sandbox query timed out after {TimeoutSeconds}s for transaction {TransactionCode}.",
                _options.GatewayTimeoutSeconds,
                orderId);
            return new GatewayQueryTransactionResult(
                GatewayTransactionState.UncertainOrTimeout,
                null,
                null,
                DefaultCurrency,
                null,
                null,
                "Payment gateway query timed out.",
                "gateway_timeout");
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(
                ex,
                "MoMo Sandbox query failed with network error for transaction {TransactionCode}.",
                orderId);
            return new GatewayQueryTransactionResult(
                GatewayTransactionState.UncertainOrTimeout,
                null,
                null,
                DefaultCurrency,
                null,
                null,
                "Payment gateway query network request failed.",
                "gateway_network_error");
        }
    }

    public GatewayWebhookVerificationResult VerifyAndParseWebhook(GatewayWebhookPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        if (string.IsNullOrWhiteSpace(_options.PartnerCode) ||
            string.IsNullOrWhiteSpace(_options.AccessKey) ||
            string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            return GatewayWebhookVerificationResult.InvalidPayload(
                "payment_gateway_not_configured",
                "MoMo Sandbox webhook verification credentials are not configured.");
        }

        if (string.IsNullOrWhiteSpace(payload.RawBody))
        {
            return GatewayWebhookVerificationResult.InvalidPayload(
                "empty_webhook_body",
                "Webhook body is required.");
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(payload.RawBody);
        }
        catch (JsonException)
        {
            return GatewayWebhookVerificationResult.InvalidPayload(
                "malformed_webhook_json",
                "Webhook body is not valid JSON.");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return GatewayWebhookVerificationResult.InvalidPayload(
                    "malformed_webhook_json",
                    "Webhook payload must be a JSON object.");
            }

            var root = doc.RootElement;
            if (!TryGetRequiredString(root, "partnerCode", out var partnerCode) ||
                !TryGetRequiredString(root, "orderId", out var orderId) ||
                !TryGetRequiredString(root, "requestId", out var requestId) ||
                !TryGetRequiredInt64(root, "amount", out var amount) ||
                !TryGetStringOrEmpty(root, "orderInfo", out var orderInfo) ||
                !TryGetStringOrEmpty(root, "orderType", out var orderType) ||
                !TryGetRequiredInt64(root, "transId", out var transId) ||
                !TryGetRequiredInt32(root, "resultCode", out var resultCode) ||
                !TryGetStringOrEmpty(root, "message", out var message) ||
                !TryGetStringOrEmpty(root, "payType", out var payType) ||
                !TryGetRequiredInt64(root, "responseTime", out var responseTime) ||
                !TryGetStringOrEmpty(root, "extraData", out var extraData) ||
                !TryGetRequiredString(root, "signature", out var providedSignature))
            {
                return GatewayWebhookVerificationResult.InvalidPayload(
                    "missing_required_webhook_fields",
                    "Webhook payload is missing required MoMo v2 IPN fields.");
            }

            if (!string.Equals(partnerCode, _options.PartnerCode, StringComparison.Ordinal))
            {
                _logger.LogWarning("Rejected MoMo IPN webhook due to partnerCode mismatch for order {OrderId}.", orderId);
                return GatewayWebhookVerificationResult.InvalidSignature("Webhook partnerCode does not match configured sandbox partner.");
            }

            if (root.TryGetProperty("accessKey", out var payloadAccessKeyElement) &&
                payloadAccessKeyElement.ValueKind == JsonValueKind.String)
            {
                var payloadAccessKey = payloadAccessKeyElement.GetString() ?? string.Empty;
                if (!FixedTimeEqualsUtf8(payloadAccessKey, _options.AccessKey))
                {
                    _logger.LogWarning("Rejected MoMo IPN webhook due to accessKey mismatch for order {OrderId}.", orderId);
                    return GatewayWebhookVerificationResult.InvalidSignature("Webhook accessKey does not match configured sandbox credentials.");
                }
            }

            var rawSignature = BuildIpnRawSignature(
                accessKey: _options.AccessKey,
                amount: amount,
                extraData: extraData,
                message: message,
                orderId: orderId,
                orderInfo: orderInfo,
                orderType: orderType,
                partnerCode: partnerCode,
                payType: payType,
                requestId: requestId,
                responseTime: responseTime,
                resultCode: resultCode,
                transId: transId);

            var expectedSignature = ComputeHmacSha256Hex(rawSignature, _options.SecretKey);
            if (!FixedTimeEqualsUtf8(providedSignature.Trim().ToLowerInvariant(), expectedSignature))
            {
                _logger.LogWarning("Rejected MoMo IPN webhook due to invalid HMAC-SHA256 signature for order {OrderId}.", orderId);
                return GatewayWebhookVerificationResult.InvalidSignature("Webhook signature verification failed.");
            }

            var currency = DefaultCurrency;
            if (root.TryGetProperty("currency", out var currencyElement) && currencyElement.ValueKind == JsonValueKind.String)
            {
                var rawCurrency = currencyElement.GetString();
                if (!string.IsNullOrWhiteSpace(rawCurrency))
                {
                    currency = rawCurrency.Trim().ToUpperInvariant();
                }
            }

            var state = MapMoMoResultCode(resultCode);
            var codeText = resultCode.ToString(CultureInfo.InvariantCulture);
            var transIdText = transId > 0 ? transId.ToString(CultureInfo.InvariantCulture) : null;
            if (state == GatewayTransactionState.Succeeded && (transIdText is null || amount <= 0))
            {
                _logger.LogWarning(
                    "Rejected signed MoMo IPN success webhook for order {OrderId} because transId ({TransId}) or amount ({Amount}) is missing or non-positive.",
                    orderId,
                    transId,
                    amount);
                return new GatewayWebhookVerificationResult(
                    IsSignatureValid: true,
                    IsPayloadValid: false,
                    RejectionCode: "invalid_provider_transaction_id",
                    RejectionReason: "Webhook success notification requires a valid positive provider transaction identifier and amount.",
                    Event: null);
            }

            var eventTimeUtc = responseTime > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(responseTime)
                : DateTimeOffset.UtcNow;
            var eventKey = $"momo:{orderId}:{transId}:{resultCode}";

            var verifiedEvent = new GatewayVerifiedWebhookEvent(
                Provider: ProviderName,
                EventKey: eventKey,
                TransactionCode: orderId,
                ProviderOrderId: orderId,
                ProviderTransactionId: transIdText,
                Amount: amount,
                Currency: currency,
                State: state,
                EventTimeUtc: eventTimeUtc,
                ProviderResponseCode: codeText,
                ProviderResponseMessage: message,
                FailureCode: state is GatewayTransactionState.Failed or GatewayTransactionState.Expired
                    ? $"momo_{codeText}"
                    : null);

            return GatewayWebhookVerificationResult.Valid(verifiedEvent);
        }
    }

    public static string BuildCreateRawSignature(
        string accessKey,
        long amount,
        string extraData,
        string ipnUrl,
        string orderId,
        string orderInfo,
        string partnerCode,
        string redirectUrl,
        string requestId,
        string requestType) =>
        $"accessKey={accessKey}&amount={amount.ToString(CultureInfo.InvariantCulture)}&extraData={extraData}&ipnUrl={ipnUrl}&orderId={orderId}&orderInfo={orderInfo}&partnerCode={partnerCode}&redirectUrl={redirectUrl}&requestId={requestId}&requestType={requestType}";

    public static string BuildQueryRawSignature(
        string accessKey,
        string orderId,
        string partnerCode,
        string requestId) =>
        $"accessKey={accessKey}&orderId={orderId}&partnerCode={partnerCode}&requestId={requestId}";

    public static string BuildIpnRawSignature(
        string accessKey,
        long amount,
        string extraData,
        string message,
        string orderId,
        string orderInfo,
        string orderType,
        string partnerCode,
        string payType,
        string requestId,
        long responseTime,
        int resultCode,
        long transId) =>
        $"accessKey={accessKey}&amount={amount.ToString(CultureInfo.InvariantCulture)}&extraData={extraData}&message={message}&orderId={orderId}&orderInfo={orderInfo}&orderType={orderType}&partnerCode={partnerCode}&payType={payType}&requestId={requestId}&responseTime={responseTime.ToString(CultureInfo.InvariantCulture)}&resultCode={resultCode.ToString(CultureInfo.InvariantCulture)}&transId={transId.ToString(CultureInfo.InvariantCulture)}";

    public static string ComputeHmacSha256Hex(string rawData, string secretKey)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secretKey);
        var dataBytes = Encoding.UTF8.GetBytes(rawData);
        var hash = HMACSHA256.HashData(keyBytes, dataBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static GatewayTransactionState MapMoMoResultCode(int resultCode) =>
        resultCode switch
        {
            0 => GatewayTransactionState.Succeeded,
            1000 or 7000 or 7001 or 7002 or 9000 => GatewayTransactionState.Pending,
            1005 => GatewayTransactionState.Expired,
            42 => GatewayTransactionState.NotFound,
            1001 or 1002 or 1003 or 1004 or 1006 or 1007 or 1017 or 1026 or 1080 or 1081 or 4001 or 4010 or 4011 or 4100 =>
                GatewayTransactionState.Failed,
            _ => GatewayTransactionState.UncertainOrTimeout
        };

    public static bool IsDefiniteCreateRejectionCode(int resultCode) =>
        resultCode is 11 or 12 or 13 or 20 or 21 or 22 or 4001 or 4100;

    private void EnsureSandboxConfiguredAndSafe(string endpointUrl)
    {
        if (!_options.Enabled)
        {
            throw new DepositGatewayUnavailableException(
                "deposit_payment_disabled",
                "Deposit payment feature is currently disabled.");
        }

        if (!string.Equals(_options.Environment?.Trim(), DepositPaymentOptions.SandboxEnvironment, StringComparison.OrdinalIgnoreCase) ||
            !DepositPaymentOptionsValidator.IsAllowedSandboxEndpoint(endpointUrl))
        {
            throw new DepositGatewayUnavailableException(
                "sandbox_endpoint_violation",
                "Refused outbound payment call because configured endpoint is not an approved MoMo Sandbox HTTPS URL.");
        }

        if (string.IsNullOrWhiteSpace(_options.PartnerCode) ||
            string.IsNullOrWhiteSpace(_options.AccessKey) ||
            string.IsNullOrWhiteSpace(_options.SecretKey))
        {
            throw new DepositGatewayUnavailableException(
                "payment_gateway_not_configured",
                "MoMo Sandbox credentials are not configured in this environment.");
        }
    }

    private static bool IsValidHttpsPayUrl(string? payUrl) =>
        !string.IsNullOrWhiteSpace(payUrl) &&
        Uri.TryCreate(payUrl.Trim(), UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static string SanitizeOrderInfo(string orderInfo)
    {
        var trimmed = string.IsNullOrWhiteSpace(orderInfo) ? "Room deposit payment" : orderInfo.Trim();
        return trimmed.Length <= 250 ? trimmed : trimmed[..250];
    }

    private static bool FixedTimeEqualsUtf8(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private static string? GetOptionalString(JsonElement root, string name)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var element) && element.ValueKind == JsonValueKind.String)
        {
            return element.GetString();
        }

        return null;
    }

    private static bool TryGetOptionalInt64(JsonElement root, string name, out long value)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var element))
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value))
            {
                return true;
            }

            if (element.ValueKind == JsonValueKind.String &&
                long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement root, string name, out JsonElement element)
    {
        if (root.TryGetProperty(name, out element))
        {
            return true;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                element = property.Value;
                return true;
            }
        }

        element = default;
        return false;
    }

    private static bool TryGetRequiredString(JsonElement root, string name, out string value)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var element) && element.ValueKind == JsonValueKind.String)
        {
            var str = element.GetString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                value = str;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetStringOrEmpty(JsonElement root, string name, out string value)
    {
        if (!TryGetPropertyCaseInsensitive(root, name, out var element))
        {
            value = string.Empty;
            return false;
        }

        if (element.ValueKind == JsonValueKind.Null)
        {
            value = string.Empty;
            return true;
        }

        if (element.ValueKind == JsonValueKind.String)
        {
            value = element.GetString() ?? string.Empty;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetRequiredInt64(JsonElement root, string name, out long value)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var element))
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out value))
            {
                return true;
            }

            if (element.ValueKind == JsonValueKind.String &&
                long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static bool TryGetRequiredInt32(JsonElement root, string name, out int value)
    {
        if (TryGetPropertyCaseInsensitive(root, name, out var element))
        {
            if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value))
            {
                return true;
            }

            if (element.ValueKind == JsonValueKind.String &&
                int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private sealed record MoMoCreateRequest(
        string PartnerCode,
        string RequestId,
        long Amount,
        string OrderId,
        string OrderInfo,
        string RedirectUrl,
        string IpnUrl,
        string Lang,
        string RequestType,
        bool AutoCapture,
        string ExtraData,
        string Signature);

    private sealed record MoMoQueryRequest(
        string PartnerCode,
        string RequestId,
        string OrderId,
        string Lang,
        string Signature);
}
