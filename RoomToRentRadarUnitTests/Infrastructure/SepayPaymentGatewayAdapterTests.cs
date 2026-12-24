using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class SepayPaymentGatewayAdapterTests
{
    private const string MerchantId = "merchant-test";
    private const string CheckoutSecretKey = "checkout-secret-test";
    private const string IpnSecretKey = "ipn-secret-test";
    private const string CheckoutInitUrl = "https://pay-sandbox.sepay.vn/v1/checkout/init";
    private const string OrderApiBaseUrl = "https://pgapi-sandbox.sepay.vn";
    private const string PaymentOrderId = "0123456789abcdef0123456789abcdef";
    private const string ProviderOrderRef = "RTR-0123456789ab-A1";
    private const string ReturnUrlString =
        "https://example.test/api/payments/return?orderId=0123456789abcdef0123456789abcdef";
    private const string ExpectedCheckoutSignature = "PtGPt8fqtTi7Pw8F2Qc5mEz5T1w3mPhkuGk1q7bb4hc=";
    private const string OrderPaidNotificationId =
        "3975b6bfc68815c2a4bc23f3b54f4463c5a6d6cef0a4d986665765cf14b42565";
    private const string TransactionVoidNotificationId =
        "3ffc9b73e63b3b386aa4334386533d169a5b98a72e75b336d8f66c1aef106e20";
    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

    private static readonly string[] RequiredIpnFields =
    [
        "notification_type",
        "order.order_invoice_number",
        "order.order_amount",
        "order.order_currency",
        "order.order_status",
        "transaction.transaction_id",
        "transaction.transaction_status",
        "transaction.transaction_amount",
        "transaction.transaction_currency"
    ];

    private static readonly string[] ExpectedCheckoutFieldOrder =
    [
        "order_amount",
        "merchant",
        "currency",
        "operation",
        "order_description",
        "order_invoice_number",
        "success_url",
        "error_url",
        "cancel_url",
        "signature"
    ];

    [Test]
    public void BuildSignedCheckoutForm_ValidRequest_ReturnsExactFieldsActionAndSignature()
    {
        var adapter = CreateAdapter(ThrowingHandler());

        var form = adapter.BuildSignedCheckoutForm(CreateCheckoutRequest());

        Assert.Multiple(() =>
        {
            Assert.That(adapter.Provider, Is.EqualTo(PaymentProvider.SepayGateway));
            Assert.That(form.FormActionUrl, Is.EqualTo(new Uri(CheckoutInitUrl)));
            Assert.That(form.FormActionUrl.AbsoluteUri, Is.EqualTo(CheckoutInitUrl));
            Assert.That(form.FormActionOrigin, Is.EqualTo("https://pay-sandbox.sepay.vn"));
            Assert.That(form.FormFields.Keys.ToArray(), Is.EqualTo(ExpectedCheckoutFieldOrder));
            Assert.That(form.FormFields.Count, Is.EqualTo(10));
            Assert.That(form.FormFields["order_amount"], Is.EqualTo("2000000"));
            Assert.That(form.FormFields["merchant"], Is.EqualTo(MerchantId));
            Assert.That(form.FormFields["currency"], Is.EqualTo("VND"));
            Assert.That(form.FormFields["operation"], Is.EqualTo("PURCHASE"));
            Assert.That(
                form.FormFields["order_description"],
                Is.EqualTo($"RoomToRentRadar room deposit {ProviderOrderRef}"));
            Assert.That(form.FormFields["order_invoice_number"], Is.EqualTo(ProviderOrderRef));
            Assert.That(form.FormFields["success_url"], Is.EqualTo(ReturnUrlString));
            Assert.That(form.FormFields["error_url"], Is.EqualTo(ReturnUrlString));
            Assert.That(form.FormFields["cancel_url"], Is.EqualTo(ReturnUrlString));
            Assert.That(form.FormFields["signature"], Is.EqualTo(ExpectedCheckoutSignature));
        });
    }

    [Test]
    public void BuildSignedCheckoutForm_DifferentAmount_ChangesSignature()
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var original = adapter.BuildSignedCheckoutForm(CreateCheckoutRequest());
        var changed = adapter.BuildSignedCheckoutForm(CreateCheckoutRequest() with { AmountVnd = 2_000_001 });

        Assert.Multiple(() =>
        {
            Assert.That(changed.FormFields["order_amount"], Is.EqualTo("2000001"));
            Assert.That(changed.FormFields["signature"], Is.Not.EqualTo(ExpectedCheckoutSignature));
            Assert.That(changed.FormFields["signature"], Is.Not.EqualTo(original.FormFields["signature"]));
        });
    }

    [Test]
    public void BuildSignedCheckoutForm_WhitespacePaddedSettingsAndReference_TrimsValuesAndKeepsSignature()
    {
        var settings = CreateSettings();
        settings.MerchantId = $" {MerchantId} ";
        settings.CheckoutInitUrl = $" {CheckoutInitUrl} ";
        var adapter = CreateAdapter(ThrowingHandler(), settings);
        var request = CreateCheckoutRequest() with { ProviderOrderRef = $"  {ProviderOrderRef}  " };

        var form = adapter.BuildSignedCheckoutForm(request);

        Assert.Multiple(() =>
        {
            Assert.That(form.FormActionUrl.AbsoluteUri, Is.EqualTo(CheckoutInitUrl));
            Assert.That(form.FormFields["merchant"], Is.EqualTo(MerchantId));
            Assert.That(form.FormFields["order_invoice_number"], Is.EqualTo(ProviderOrderRef));
            Assert.That(
                form.FormFields["order_description"],
                Is.EqualTo($"RoomToRentRadar room deposit {ProviderOrderRef}"));
            Assert.That(form.FormFields["signature"], Is.EqualTo(ExpectedCheckoutSignature));
        });
    }

    [TestCase(0L)]
    [TestCase(-1L)]
    public void BuildSignedCheckoutForm_NonPositiveAmount_ThrowsValidationFailed(long amountVnd)
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with { AmountVnd = amountVnd };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void BuildSignedCheckoutForm_InvalidCurrency_ThrowsValidationFailed()
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with { Currency = (PaymentCurrency)99 };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void BuildSignedCheckoutForm_NonPositiveAttemptNumber_ThrowsValidationFailed(int attemptNumber)
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with { AttemptNumber = attemptNumber };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void BuildSignedCheckoutForm_BlankProviderOrderRef_ThrowsValidationFailed(string providerOrderRef)
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with { ProviderOrderRef = providerOrderRef };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void BuildSignedCheckoutForm_BlankPaymentOrderId_ThrowsValidationFailed(string paymentOrderId)
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with { PaymentOrderId = paymentOrderId };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void BuildSignedCheckoutForm_NonHttpsReturnUrl_ThrowsValidationFailed()
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with
        {
            ReturnUrl = new Uri("http://example.test/api/payments/return")
        };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void BuildSignedCheckoutForm_RelativeReturnUrl_ThrowsValidationFailed()
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var request = CreateCheckoutRequest() with
        {
            ReturnUrl = new Uri("/api/payments/return", UriKind.Relative)
        };

        var exception = Assert.Throws<DomainValidationException>(() => adapter.BuildSignedCheckoutForm(request));

        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
    }

    [Test]
    public void BuildSignedCheckoutForm_NullRequest_ThrowsArgumentNullException()
    {
        var adapter = CreateAdapter(ThrowingHandler());

        Assert.Throws<ArgumentNullException>(() => adapter.BuildSignedCheckoutForm(null!));
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ValidBodyWithMissingOrWrongSecret_ReturnsRejected()
    {
        var body = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var expectedHash = Sha256Hex(body);
        var adapter = CreateAdapter(ThrowingHandler());

        foreach (var secretHeader in new string?[] { null, string.Empty, "wrong-secret", $"{IpnSecretKey} " })
        {
            var result = adapter.AuthenticateAndNormalizeWebhook(body, secretHeader);

            Assert.Multiple(() =>
            {
                Assert.That(result.IsAuthenticated, Is.False);
                Assert.That(result.IsMalformedPayload, Is.False);
                Assert.That(result.NormalizedPayload, Is.Null);
                Assert.That(result.PayloadSha256, Is.EqualTo(expectedHash));
                Assert.That(result.PayloadSha256, Does.Match("^[0-9a-f]{64}$"));
                Assert.That(result.PayloadSha256, Does.Not.Contain("wrong-secret"));
            });
        }
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_BlankConfiguredSecret_ReturnsRejected()
    {
        var body = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var settings = CreateSettings();
        settings.IpnSecretKey = "   ";
        var adapter = CreateAdapter(ThrowingHandler(), settings);

        foreach (var secretHeader in new[] { IpnSecretKey, "   " })
        {
            var result = adapter.AuthenticateAndNormalizeWebhook(body, secretHeader);

            AssertRejected(result, Sha256Hex(body));
        }
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_EmptyBodyWithWrongSecret_ReturnsRejectedWithEmptyBytesHash()
    {
        var adapter = CreateAdapter(ThrowingHandler());

        var result = adapter.AuthenticateAndNormalizeWebhook(ReadOnlySpan<byte>.Empty, "wrong-secret");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.False);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.PayloadSha256, Is.EqualTo(EmptySha256));
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_WrongSecretWithMalformedBody_ReturnsRejectedNotMalformed()
    {
        var body = Encoding.UTF8.GetBytes("{not-json");
        var adapter = CreateAdapter(ThrowingHandler());

        var result = adapter.AuthenticateAndNormalizeWebhook(body, "wrong-secret");

        AssertRejected(result, Sha256Hex(body));
    }

    [TestCase("{not-json")]
    [TestCase("")]
    [TestCase("[]")]
    [TestCase("null")]
    [TestCase("\"ORDER_PAID\"")]
    public void AuthenticateAndNormalizeWebhook_ValidSecretWithInvalidJsonOrNonObjectRoot_ReturnsMalformed(string rawBody)
    {
        var body = Encoding.UTF8.GetBytes(rawBody);
        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [TestCase("order")]
    [TestCase("transaction")]
    public void AuthenticateAndNormalizeWebhook_MissingContainerObject_ReturnsMalformed(string containerName)
    {
        var payload = CreateValidIpnPayload();
        payload.Remove(containerName);
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [TestCase("order")]
    [TestCase("transaction")]
    public void AuthenticateAndNormalizeWebhook_NonObjectContainer_ReturnsMalformed(string containerName)
    {
        var payload = CreateValidIpnPayload();
        SetJsonProperty(payload, containerName, JsonValue.Create("not-an-object"));
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [TestCaseSource(nameof(RequiredIpnFields))]
    public void AuthenticateAndNormalizeWebhook_MissingRequiredField_ReturnsMalformed(string fieldPath)
    {
        var payload = CreateValidIpnPayload();
        RemoveJsonProperty(payload, fieldPath);
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [TestCaseSource(nameof(RequiredIpnFields))]
    public void AuthenticateAndNormalizeWebhook_WrongTypedRequiredField_ReturnsMalformed(string fieldPath)
    {
        var payload = CreateValidIpnPayload();
        SetJsonProperty(payload, fieldPath, JsonValue.Create(12345));
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [TestCaseSource(nameof(RequiredIpnFields))]
    public void AuthenticateAndNormalizeWebhook_BlankRequiredField_ReturnsMalformed(string fieldPath)
    {
        var payload = CreateValidIpnPayload();
        SetJsonProperty(payload, fieldPath, JsonValue.Create("   "));
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        AssertMalformed(result, Sha256Hex(body));
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ValidOrderPaidPayload_NormalizesWhitelistedFieldsAndDiscardsSensitiveData()
    {
        var body = Encoding.UTF8.GetBytes(CreateSensitiveOrderPaidPayload().ToJsonString());
        var adapter = CreateAdapter(ThrowingHandler());

        var result = adapter.AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        var payload = result.NormalizedPayload;
        Assert.That(payload, Is.Not.Null);
        var serialized = JsonSerializer.Serialize(payload);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.PayloadSha256, Is.EqualTo(Sha256Hex(body)));
            Assert.That(payload!.NotificationId, Is.EqualTo(OrderPaidNotificationId));
            Assert.That(payload.NotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(payload.Order.OrderInvoiceNumber, Is.EqualTo(ProviderOrderRef));
            Assert.That(payload.Order.OrderAmount, Is.EqualTo("50000"));
            Assert.That(payload.Order.OrderCurrency, Is.EqualTo("VND"));
            Assert.That(payload.Order.OrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(payload.Transaction.TransactionId, Is.EqualTo("TX-123"));
            Assert.That(payload.Transaction.TransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(payload.Transaction.TransactionAmount, Is.EqualTo("50000"));
            Assert.That(payload.Transaction.TransactionCurrency, Is.EqualTo("VND"));
            foreach (var sensitiveValue in new[]
                     {
                         "4111111111111111",
                         "NGUYEN VAN A",
                         "12/30",
                         "customer-secret",
                         "203.0.113.10",
                         "Mozilla/5.0",
                         "SEPAY-ORDER-1",
                         "SEPAY-TX-1",
                         "private-order-description",
                         "custom-secret"
                     })
            {
                Assert.That(serialized, Does.Not.Contain(sensitiveValue));
            }
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_WhitespacePaddedFields_TrimsValuesAndKeepsNotificationId()
    {
        var payload = CreateValidIpnPayload();
        SetJsonProperty(payload, "notification_type", JsonValue.Create("  ORDER_PAID  "));
        SetJsonProperty(payload, "order.order_invoice_number", JsonValue.Create($"  {ProviderOrderRef}  "));
        SetJsonProperty(payload, "order.order_amount", JsonValue.Create(" 50000.00 "));
        SetJsonProperty(payload, "order.order_currency", JsonValue.Create(" VND "));
        SetJsonProperty(payload, "order.order_status", JsonValue.Create(" CAPTURED "));
        SetJsonProperty(payload, "transaction.transaction_id", JsonValue.Create("  TX-123  "));
        SetJsonProperty(payload, "transaction.transaction_status", JsonValue.Create(" APPROVED "));
        SetJsonProperty(payload, "transaction.transaction_amount", JsonValue.Create(" 50000 "));
        SetJsonProperty(payload, "transaction.transaction_currency", JsonValue.Create(" VND "));
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        var normalized = result.NormalizedPayload;
        Assert.That(normalized, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(normalized!.NotificationId, Is.EqualTo(OrderPaidNotificationId));
            Assert.That(normalized.NotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(normalized.Order.OrderInvoiceNumber, Is.EqualTo(ProviderOrderRef));
            Assert.That(normalized.Order.OrderAmount, Is.EqualTo("50000"));
            Assert.That(normalized.Order.OrderCurrency, Is.EqualTo("VND"));
            Assert.That(normalized.Order.OrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(normalized.Transaction.TransactionId, Is.EqualTo("TX-123"));
            Assert.That(normalized.Transaction.TransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(normalized.Transaction.TransactionAmount, Is.EqualTo("50000"));
            Assert.That(normalized.Transaction.TransactionCurrency, Is.EqualTo("VND"));
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ReplayedAndTimestampChangedPayloads_KeepNotificationIdStable()
    {
        var adapter = CreateAdapter(ThrowingHandler());
        var firstBody = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var replayBody = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var timestampChangedPayload = CreateValidIpnPayload();
        timestampChangedPayload["timestamp"] = "2026-12-23T12:00:00+07:00";
        var timestampChangedBody = Encoding.UTF8.GetBytes(timestampChangedPayload.ToJsonString());

        var first = adapter.AuthenticateAndNormalizeWebhook(firstBody, IpnSecretKey);
        var replay = adapter.AuthenticateAndNormalizeWebhook(replayBody, IpnSecretKey);
        var timestampChanged = adapter.AuthenticateAndNormalizeWebhook(timestampChangedBody, IpnSecretKey);

        Assert.Multiple(() =>
        {
            Assert.That(first.NormalizedPayload!.NotificationId, Is.EqualTo(OrderPaidNotificationId));
            Assert.That(replay.NormalizedPayload!.NotificationId, Is.EqualTo(first.NormalizedPayload.NotificationId));
            Assert.That(timestampChanged.NormalizedPayload!.NotificationId,
                Is.EqualTo(first.NormalizedPayload.NotificationId));
            Assert.That(timestampChanged.PayloadSha256, Is.Not.EqualTo(first.PayloadSha256));
        });
    }

    [TestCase("order.order_amount", "50001")]
    [TestCase("order.order_currency", "USD")]
    [TestCase("order.order_status", "PENDING")]
    [TestCase("transaction.transaction_amount", "50001")]
    [TestCase("transaction.transaction_currency", "USD")]
    [TestCase("transaction.transaction_status", "PENDING")]
    public void AuthenticateAndNormalizeWebhook_ChangedEvidenceField_DerivesDistinctNotificationId(
        string fieldPath,
        string changedValue)
    {
        var payload = CreateValidIpnPayload();
        SetJsonProperty(payload, fieldPath, JsonValue.Create(changedValue));
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.NormalizedPayload, Is.Not.Null);
            Assert.That(
                result.NormalizedPayload!.NotificationId,
                Does.Match("^[0-9a-f]{64}$"));
            Assert.That(
                result.NormalizedPayload.NotificationId,
                Is.Not.EqualTo(OrderPaidNotificationId));
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_TransactionVoidPayload_DerivesDistinctNotificationId()
    {
        var payload = CreateValidIpnPayload();
        payload["notification_type"] = "TRANSACTION_VOID";
        var body = Encoding.UTF8.GetBytes(payload.ToJsonString());

        var result = CreateAdapter(ThrowingHandler()).AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        var normalized = result.NormalizedPayload;
        Assert.That(normalized, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(normalized!.NotificationType, Is.EqualTo("TRANSACTION_VOID"));
            Assert.That(normalized.NotificationId, Is.EqualTo(TransactionVoidNotificationId));
            Assert.That(normalized.NotificationId, Is.Not.EqualTo(OrderPaidNotificationId));
        });
    }

    [TestCase("300000.00", "300000")]
    [TestCase("50000.0", "50000")]
    [TestCase(" 300000.00 ", "300000")]
    [TestCase("0.00", "0")]
    [TestCase("50000", "50000")]
    [TestCase("300000.5", "300000.5")]
    [TestCase("300000.", "300000.")]
    [TestCase(".00", ".00")]
    [TestCase("1.2.0", "1.2.0")]
    [TestCase("", "")]
    public void SepayVndAmount_Normalize_VariousInputs_ReturnsExpectedValue(string raw, string expected)
    {
        Assert.That(SepayVndAmount.Normalize(raw), Is.EqualTo(expected));
    }

    [TestCase("300000.00", true, 300000L)]
    [TestCase("50000.0", true, 50000L)]
    [TestCase("300000", true, 300000L)]
    [TestCase("0", true, 0L)]
    [TestCase("300000.5", false, 0L)]
    [TestCase("300,000", false, 0L)]
    [TestCase("-1", false, 0L)]
    [TestCase("", false, 0L)]
    [TestCase("   ", false, 0L)]
    [TestCase("abc", false, 0L)]
    public void SepayVndAmount_TryParse_VariousInputs_ReturnsExpectedResult(
        string raw,
        bool expectedSuccess,
        long expectedAmount)
    {
        var success = SepayVndAmount.TryParse(raw, out var amount);

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.EqualTo(expectedSuccess));
            Assert.That(amount, Is.EqualTo(expectedAmount));
        });
    }

    [Test]
    public void SepayVndAmount_TryParse_NullInput_ReturnsFalse()
    {
        var success = SepayVndAmount.TryParse(null, out var amount);

        Assert.Multiple(() =>
        {
            Assert.That(success, Is.False);
            Assert.That(amount, Is.Zero);
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedResponse_ReturnsCapturedWithParsedFieldsAndSendsAuthenticatedGet()
    {
        var declinedTransaction = CreateTransaction(
            status: "DECLINED",
            transactionId: "TX-DECLINED",
            id: "SEPAY-TX-DECLINED",
            amount: "300000",
            currency: "VND");
        declinedTransaction["card_number"] = "4111111111111111";
        declinedTransaction["card_holder_name"] = "NGUYEN VAN A";
        declinedTransaction["card_expiry"] = "12/30";
        var approvedTransaction = CreateTransaction(
            status: "APPROVED",
            transactionId: "TX-123",
            id: "SEPAY-TX-123",
            type: "PAYMENT",
            amount: "300000",
            currency: "VND");
        approvedTransaction["card_number"] = "4111111111111111";
        approvedTransaction["card_holder_name"] = "NGUYEN VAN A";
        var responseBody = CreateLookupResponse(
            orderAmount: "300000.00",
            orderCurrency: "VND",
            orderId: "SEPAY-ORDER-1",
            transactions: CreateTransactions(declinedTransaction, approvedTransaction));

        HttpMethod? method = null;
        Uri? requestUri = null;
        string? authorizationHeader = null;
        string? acceptHeader = null;
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            method = request.Method;
            requestUri = request.RequestUri;
            authorizationHeader = request.Headers.Authorization?.ToString();
            acceptHeader = request.Headers.Accept.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json")
            });
        });
        var adapter = CreateAdapter(handler);

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        var serialized = JsonSerializer.Serialize(result);
        var expectedAuthorization =
            $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"{MerchantId}:{CheckoutSecretKey}"))}";
        Assert.Multiple(() =>
        {
            Assert.That(method, Is.EqualTo(HttpMethod.Get));
            Assert.That(requestUri, Is.EqualTo(new Uri($"{OrderApiBaseUrl}/v1/order/detail/{ProviderOrderRef}")));
            Assert.That(authorizationHeader, Is.EqualTo(expectedAuthorization));
            Assert.That(acceptHeader, Is.EqualTo("application/json"));
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(result.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo("TX-123"));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(result.NormalizedFailureCode, Is.Null);
            Assert.That(serialized, Does.Not.Contain("4111111111111111"));
            Assert.That(serialized, Does.Not.Contain("NGUYEN VAN A"));
            Assert.That(serialized, Does.Not.Contain("TX-DECLINED"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_ProviderOrderRefWithPathSeparator_EscapesAndTrimsReference()
    {
        Uri? requestUri = null;
        var handler = new StubHttpMessageHandler((request, _) =>
        {
            requestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        var adapter = CreateAdapter(handler);

        var result = await adapter.LookupOrderAsync("  RTR-a/b  ");

        Assert.Multiple(() =>
        {
            Assert.That(requestUri!.AbsoluteUri, Is.EqualTo($"{OrderApiBaseUrl}/v1/order/detail/RTR-a%2Fb"));
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.NotFoundAtProvider));
            Assert.That(result.ProviderOrderRef, Is.EqualTo("RTR-a/b"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedWithoutTransactionId_FallsBackToTransactionIdField()
    {
        var body = CreateLookupResponse(
            transactions: CreateTransactions(CreateTransaction(
                status: "APPROVED",
                transactionId: "   ",
                id: "SEPAY-TX-FALLBACK-1",
                type: null,
                amount: "300000.00",
                currency: "VND")));

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo("SEPAY-TX-FALLBACK-1"));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedWithNonVndCurrency_ReturnsCapturedWithReportedCurrency()
    {
        var body = CreateLookupResponse(
            orderAmount: "300000.00",
            orderCurrency: "USD",
            transactions: CreateTransactions(CreateTransaction(
                status: "APPROVED",
                transactionId: "TX-USD",
                id: "SEPAY-TX-USD",
                amount: "300000",
                currency: "USD")));

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ReportedCurrency, Is.EqualTo("USD"));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo("TX-USD"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_AuthenticationNotNeeded_ReturnsPending()
    {
        var body = CreateLookupResponse(
            orderStatus: "AUTHENTICATION_NOT_NEEDED",
            transactions: CreateTransactions(CreateTransaction(
                status: "PENDING",
                transactionId: "TX-PENDING",
                id: "SEPAY-TX-PENDING",
                amount: "300000",
                currency: "VND")));

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
            Assert.That(result.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo("PENDING"));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo("TX-PENDING"));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(result.NormalizedFailureCode, Is.Null);
        });
    }

    [Test]
    public async Task LookupOrderAsync_AuthenticationNotNeededWithoutTransactions_LeavesTransactionFieldsNull()
    {
        var body = CreateLookupResponse(orderStatus: "AUTHENTICATION_NOT_NEEDED");

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
            Assert.That(result.ProviderTransactionStatus, Is.Null);
            Assert.That(result.ProviderTransactionRef, Is.Null);
            Assert.That(result.NormalizedFailureCode, Is.Null);
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
        });
    }

    [Test]
    public async Task LookupOrderAsync_AuthenticationNotNeededWithApprovedTransaction_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            orderStatus: "AUTHENTICATION_NOT_NEEDED",
            transactions: CreateTransactions(CreateTransaction(status: "APPROVED")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [Test]
    public async Task LookupOrderAsync_Http404_ReturnsNotFoundAtProvider()
    {
        var adapter = CreateAdapter(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.NotFoundAtProvider));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.Null);
            Assert.That(result.ProviderTransactionStatus, Is.Null);
            Assert.That(result.ProviderInternalOrderId, Is.Null);
            Assert.That(result.ProviderTransactionRef, Is.Null);
            Assert.That(result.ReportedAmountRaw, Is.Null);
            Assert.That(result.ReportedCurrency, Is.Null);
            Assert.That(result.NormalizedFailureCode, Is.Null);
        });
    }

    [Test]
    public async Task LookupOrderAsync_CancelledWithoutApprovedTransaction_ReturnsTerminalAttemptFailed()
    {
        var body = CreateLookupResponse(
            orderStatus: "CANCELLED",
            transactions: CreateTransactions(CreateTransaction(
                status: "DECLINED",
                transactionId: "TX-DECLINED",
                id: "SEPAY-TX-DECLINED",
                amount: "300000",
                currency: "VND")));

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.TerminalAttemptFailed));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.Voided));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("CANCELLED"));
            Assert.That(result.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo("DECLINED"));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo("TX-DECLINED"));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(result.NormalizedFailureCode, Is.EqualTo("ORDER_CANCELLED"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CancelledWithoutTransactions_LeavesTransactionFieldsNull()
    {
        var body = CreateLookupResponse(orderStatus: "CANCELLED");

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.TerminalAttemptFailed));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("CANCELLED"));
            Assert.That(result.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(result.ProviderTransactionStatus, Is.Null);
            Assert.That(result.ProviderTransactionRef, Is.Null);
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("300000"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(result.NormalizedFailureCode, Is.EqualTo("ORDER_CANCELLED"));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CancelledWithMultipleTransactions_LeavesTransactionFieldsNull()
    {
        var body = CreateLookupResponse(
            orderStatus: "CANCELLED",
            transactions: CreateTransactions(
                CreateTransaction(status: "DECLINED", transactionId: "TX-1", id: "SEPAY-TX-1"),
                CreateTransaction(status: "DECLINED", transactionId: "TX-2", id: "SEPAY-TX-2")));

        var result = await LookupAsync(body);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.TerminalAttemptFailed));
            Assert.That(result.ProviderTransactionStatus, Is.Null);
            Assert.That(result.ProviderTransactionRef, Is.Null);
            Assert.That(result.NormalizedFailureCode, Is.EqualTo("ORDER_CANCELLED"));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CancelledWithApprovedTransaction_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            orderStatus: "CANCELLED",
            transactions: CreateTransactions(CreateTransaction(status: "APPROVED")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [TestCase(HttpStatusCode.Unauthorized)]
    [TestCase(HttpStatusCode.Forbidden)]
    [TestCase(HttpStatusCode.TooManyRequests)]
    [TestCase(HttpStatusCode.InternalServerError)]
    [TestCase(HttpStatusCode.ServiceUnavailable)]
    [TestCase(HttpStatusCode.BadRequest)]
    public async Task LookupOrderAsync_NonOkHttpStatus_ThrowsPaymentProviderUnavailableException(HttpStatusCode status)
    {
        var adapter = CreateAdapter(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(status))));

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef),
            Throws.TypeOf<PaymentProviderUnavailableException>());
    }

    [Test]
    public async Task LookupOrderAsync_HttpRequestException_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = CreateAdapter(new StubHttpMessageHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("network down"))));

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef),
            Throws.TypeOf<PaymentProviderUnavailableException>()
                .With.Property("InnerException")
                .InstanceOf<HttpRequestException>());
    }

    [Test]
    public async Task LookupOrderAsync_TimeoutWithoutCallerCancellation_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = CreateAdapter(new StubHttpMessageHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("timeout"))));

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef),
            Throws.TypeOf<PaymentProviderUnavailableException>()
                .With.Property("InnerException")
                .InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task LookupOrderAsync_BodyReadFailure_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = CreateAdapter(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ThrowingHttpContent(new IOException("connection reset"))
            })));

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef),
            Throws.TypeOf<PaymentProviderUnavailableException>());
    }

    [Test]
    public async Task LookupOrderAsync_InvalidJsonResponse_ThrowsPaymentProviderUnavailableException()
    {
        foreach (var body in new[] { "{not-json", string.Empty })
        {
            var adapter = CreateAdapter(JsonHandler(body));
            await Assert.ThatAsync(
                async () => await adapter.LookupOrderAsync(ProviderOrderRef),
                Throws.TypeOf<PaymentProviderUnavailableException>());
        }
    }

    [Test]
    public async Task LookupOrderAsync_MissingOrInvalidDataEnvelope_ThrowsPaymentProviderUnavailableException()
    {
        var bodies = new[]
        {
            "{}",
            """{"status":"success"}""",
            """{"status":"success","data":null}""",
            """{"status":"success","data":"not-an-object"}""",
            """{"data":[]}"""
        };

        foreach (var body in bodies)
        {
            var adapter = CreateAdapter(JsonHandler(body));
            await Assert.ThatAsync(
                async () => await adapter.LookupOrderAsync(ProviderOrderRef),
                Throws.TypeOf<PaymentProviderUnavailableException>());
        }
    }

    [Test]
    public async Task LookupOrderAsync_MissingRequiredOrderFields_ThrowsPaymentProviderUnavailableException()
    {
        var bodies = new[]
        {
            CreateLookupResponseWithData(new JsonObject { ["order_status"] = "CAPTURED" }),
            CreateLookupResponseWithData(new JsonObject { ["order_invoice_number"] = ProviderOrderRef }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = "   ",
                ["order_status"] = "CAPTURED"
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "   "
            })
        };

        foreach (var body in bodies)
        {
            var adapter = CreateAdapter(JsonHandler(body));
            await Assert.ThatAsync(
                async () => await adapter.LookupOrderAsync(ProviderOrderRef),
                Throws.TypeOf<PaymentProviderUnavailableException>());
        }
    }

    [Test]
    public async Task LookupOrderAsync_UnknownOrderStatus_ThrowsPaymentProviderUnavailableException()
    {
        var bodies = new[]
        {
            CreateLookupResponse(orderStatus: "REFUNDED"),
            CreateLookupResponse(orderStatus: "PENDING")
        };

        foreach (var body in bodies)
        {
            var adapter = CreateAdapter(JsonHandler(body));
            await Assert.ThatAsync(
                async () => await adapter.LookupOrderAsync(ProviderOrderRef),
                Throws.TypeOf<PaymentProviderUnavailableException>());
        }
    }

    [Test]
    public async Task LookupOrderAsync_WrongTypedResponseFields_ThrowsPaymentProviderUnavailableException()
    {
        var bodies = new[]
        {
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = 123,
                ["order_status"] = "CAPTURED"
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = 123
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["order_amount"] = new JsonObject { ["value"] = 300000 }
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["order_currency"] = 1
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["order_id"] = JsonArrayOf(JsonValue.Create("x"))
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = new JsonObject()
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(JsonValue.Create("not-an-object"))
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject { ["transaction_id"] = "TX-1" })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject { ["transaction_status"] = "   " })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = 123
                })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = "APPROVED",
                    ["transaction_id"] = 123
                })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = "APPROVED",
                    ["id"] = 123
                })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = "APPROVED",
                    ["transaction_type"] = 123
                })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = "APPROVED",
                    ["transaction_amount"] = new JsonObject()
                })
            }),
            CreateLookupResponseWithData(new JsonObject
            {
                ["order_invoice_number"] = ProviderOrderRef,
                ["order_status"] = "CAPTURED",
                ["transactions"] = JsonArrayOf(new JsonObject
                {
                    ["transaction_status"] = "APPROVED",
                    ["transaction_currency"] = true
                })
            })
        };

        foreach (var body in bodies)
        {
            var adapter = CreateAdapter(JsonHandler(body));
            await Assert.ThatAsync(
                async () => await adapter.LookupOrderAsync(ProviderOrderRef),
                Throws.TypeOf<PaymentProviderUnavailableException>());
        }
    }

    [Test]
    public async Task LookupOrderAsync_CallerCancelled_PropagatesOperationCanceledException()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        var adapter = CreateAdapter(handler);

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef, cts.Token),
            Throws.TypeOf<OperationCanceledException>());
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task LookupOrderAsync_BlankProviderOrderRef_ThrowsArgumentException(string providerOrderRef)
    {
        var adapter = CreateAdapter(ThrowingHandler());

        await Assert.ThatAsync(
            async () => await adapter.LookupOrderAsync(providerOrderRef),
            Throws.TypeOf<ArgumentException>()
                .With.Property("ParamName")
                .EqualTo("providerOrderRef"));
    }

    [Test]
    public async Task LookupOrderAsync_InvoiceMismatch_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            orderInvoiceNumber: "RTR-OTHER-000000-A1",
            transactions: CreateTransactions(CreateTransaction()));

        var result = await LookupAsync(body);

        AssertContradictory(result);
        Assert.Multiple(() =>
        {
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(result.ProviderInternalOrderId, Is.EqualTo("SEPAY-ORDER-1"));
            Assert.That(result.ProviderTransactionRef, Is.Null);
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedWithoutApprovedTransaction_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            transactions: CreateTransactions(CreateTransaction(status: "DECLINED")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [Test]
    public async Task LookupOrderAsync_CapturedWithMultipleApprovedTransactions_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            transactions: CreateTransactions(
                CreateTransaction(transactionId: "TX-1", id: "SEPAY-TX-1"),
                CreateTransaction(transactionId: "TX-2", id: "SEPAY-TX-2")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [Test]
    public async Task LookupOrderAsync_CapturedWithBlankTransactionReference_ReturnsContradictory()
    {
        var bodies = new[]
        {
            CreateLookupResponse(transactions: CreateTransactions(
                CreateTransaction(transactionId: null, id: null))),
            CreateLookupResponse(transactions: CreateTransactions(
                CreateTransaction(transactionId: "   ", id: "  ")))
        };

        foreach (var body in bodies)
        {
            var result = await LookupAsync(body);
            AssertContradictory(result);
        }
    }

    [Test]
    public async Task LookupOrderAsync_CapturedTransactionAmountMismatch_ReturnsContradictory()
    {
        var body = CreateLookupResponse(
            orderAmount: "300000.00",
            transactions: CreateTransactions(CreateTransaction(amount: "299999", currency: "VND")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [Test]
    public async Task LookupOrderAsync_CapturedMissingOrUnparseableAmounts_ReturnsContradictory()
    {
        var bodies = new[]
        {
            CreateLookupResponse(orderAmount: null, transactions: CreateTransactions(CreateTransaction())),
            CreateLookupResponse(orderCurrency: null, transactions: CreateTransactions(CreateTransaction())),
            CreateLookupResponse(transactions: CreateTransactions(CreateTransaction(amount: null))),
            CreateLookupResponse(transactions: CreateTransactions(CreateTransaction(currency: null))),
            CreateLookupResponse(transactions: CreateTransactions(CreateTransaction(amount: "not-a-number"))),
            CreateLookupResponse(transactions: CreateTransactions(CreateTransaction(amount: "300000.5"))),
            CreateLookupResponse(
                orderAmount: "300000.5",
                transactions: CreateTransactions(CreateTransaction(amount: "300000.5")))
        };

        foreach (var body in bodies)
        {
            var result = await LookupAsync(body);
            AssertContradictory(result);
        }
    }

    [TestCase("VND", "USD")]
    [TestCase("USD", "VND")]
    public async Task LookupOrderAsync_CapturedCurrencyMismatch_ReturnsContradictory(
        string orderCurrency,
        string transactionCurrency)
    {
        var body = CreateLookupResponse(
            orderCurrency: orderCurrency,
            transactions: CreateTransactions(CreateTransaction(
                amount: "300000",
                currency: transactionCurrency)));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    [TestCase("REFUND")]
    [TestCase("VOID")]
    public async Task LookupOrderAsync_CapturedApprovedNonPaymentTransaction_ReturnsContradictory(
        string transactionType)
    {
        var body = CreateLookupResponse(
            transactions: CreateTransactions(CreateTransaction(
                status: "APPROVED",
                type: transactionType,
                amount: "300000",
                currency: "VND")));

        var result = await LookupAsync(body);

        AssertContradictory(result);
    }

    private static PaymentSettings CreateSettings() => new()
    {
        MerchantId = MerchantId,
        CheckoutSecretKey = CheckoutSecretKey,
        IpnSecretKey = IpnSecretKey,
        CheckoutInitUrl = CheckoutInitUrl,
        OrderApiBaseUrl = OrderApiBaseUrl,
        PublicBaseUrl = "https://example.test"
    };

    private static SepayPaymentGatewayAdapter CreateAdapter(HttpMessageHandler handler) =>
        CreateAdapter(handler, CreateSettings());

    private static SepayPaymentGatewayAdapter CreateAdapter(HttpMessageHandler handler, PaymentSettings settings)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = null };
        return new SepayPaymentGatewayAdapter(httpClient, settings);
    }

    private static PaymentCheckoutFormBuildRequest CreateCheckoutRequest() => new(
        PaymentOrderId: PaymentOrderId,
        AttemptNumber: 1,
        ProviderOrderRef: ProviderOrderRef,
        AmountVnd: 2_000_000,
        Currency: PaymentCurrency.VND,
        ReturnUrl: new Uri(ReturnUrlString));

    private static StubHttpMessageHandler ThrowingHandler() =>
        new((_, _) => throw new InvalidOperationException("HttpClient must not be called in this test."));

    private static StubHttpMessageHandler JsonHandler(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));

    private static async Task<PaymentProviderOrderLookupResult> LookupAsync(string responseBody)
    {
        var adapter = CreateAdapter(JsonHandler(responseBody));
        return await adapter.LookupOrderAsync(ProviderOrderRef);
    }

    private static JsonObject CreateValidIpnPayload() => new()
    {
        ["notification_type"] = "ORDER_PAID",
        ["timestamp"] = "2026-12-22T10:00:00+07:00",
        ["order"] = new JsonObject
        {
            ["order_invoice_number"] = ProviderOrderRef,
            ["order_amount"] = "50000.00",
            ["order_currency"] = "VND",
            ["order_status"] = "CAPTURED"
        },
        ["transaction"] = new JsonObject
        {
            ["transaction_id"] = "TX-123",
            ["transaction_status"] = "APPROVED",
            ["transaction_amount"] = "50000",
            ["transaction_currency"] = "VND"
        }
    };

    private static JsonObject CreateSensitiveOrderPaidPayload() => new()
    {
        ["notification_type"] = "ORDER_PAID",
        ["timestamp"] = "2026-12-22T10:00:00+07:00",
        ["user_agent"] = "Mozilla/5.0",
        ["ip_address"] = "203.0.113.10",
        ["custom_data"] = "custom-secret",
        ["order"] = new JsonObject
        {
            ["id"] = "SEPAY-ORDER-1",
            ["order_id"] = "SEPAY-ORDER-CODE-1",
            ["order_invoice_number"] = ProviderOrderRef,
            ["order_amount"] = "50000.00",
            ["order_currency"] = "VND",
            ["order_status"] = "CAPTURED",
            ["order_description"] = "private-order-description",
            ["custom_data"] = "order-custom-secret"
        },
        ["transaction"] = new JsonObject
        {
            ["id"] = "SEPAY-TX-1",
            ["transaction_id"] = "TX-123",
            ["transaction_type"] = "PAYMENT",
            ["transaction_status"] = "APPROVED",
            ["transaction_amount"] = "50000",
            ["transaction_currency"] = "VND",
            ["card_number"] = "4111111111111111",
            ["card_holder_name"] = "NGUYEN VAN A",
            ["card_expiry"] = "12/30",
            ["customer"] = "customer-secret"
        }
    };

    private static JsonObject CreateTransaction(
        string status = "APPROVED",
        string? transactionId = "TX-123",
        string? id = "SEPAY-TX-1",
        string? type = "PAYMENT",
        string? amount = "300000",
        string? currency = "VND")
    {
        var transaction = new JsonObject
        {
            ["transaction_status"] = status
        };
        if (transactionId is not null)
        {
            transaction["transaction_id"] = transactionId;
        }
        if (id is not null)
        {
            transaction["id"] = id;
        }
        if (type is not null)
        {
            transaction["transaction_type"] = type;
        }
        if (amount is not null)
        {
            transaction["transaction_amount"] = amount;
        }
        if (currency is not null)
        {
            transaction["transaction_currency"] = currency;
        }

        return transaction;
    }

    private static JsonArray CreateTransactions(params JsonObject[] transactions)
    {
        var array = new JsonArray();
        foreach (var transaction in transactions)
        {
            array.Add(transaction);
        }

        return array;
    }

    private static JsonArray JsonArrayOf(params JsonNode?[] items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            array.Add(item);
        }

        return array;
    }

    private static string CreateLookupResponse(
        string orderInvoiceNumber = ProviderOrderRef,
        string orderStatus = "CAPTURED",
        string? orderAmount = "300000.00",
        string? orderCurrency = "VND",
        string? orderId = "SEPAY-ORDER-1",
        JsonArray? transactions = null)
    {
        var data = new JsonObject
        {
            ["id"] = "SEPAY-DOCUMENT-1",
            ["order_invoice_number"] = orderInvoiceNumber,
            ["order_status"] = orderStatus
        };
        if (orderAmount is not null)
        {
            data["order_amount"] = orderAmount;
        }
        if (orderCurrency is not null)
        {
            data["order_currency"] = orderCurrency;
        }
        if (orderId is not null)
        {
            data["order_id"] = orderId;
        }
        if (transactions is not null)
        {
            data["transactions"] = transactions;
        }

        return CreateLookupResponseWithData(data);
    }

    private static string CreateLookupResponseWithData(JsonObject data) => new JsonObject
    {
        ["status"] = "success",
        ["data"] = data
    }.ToJsonString();

    private static string Sha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static void RemoveJsonProperty(JsonObject root, string path)
    {
        var segments = path.Split('.');
        var current = root;
        foreach (var segment in segments[..^1])
        {
            current = (JsonObject)current[segment]!;
        }

        current.Remove(segments[^1]);
    }

    private static void SetJsonProperty(JsonObject root, string path, JsonNode? value)
    {
        var segments = path.Split('.');
        var current = root;
        foreach (var segment in segments[..^1])
        {
            current = (JsonObject)current[segment]!;
        }

        current[segments[^1]] = value;
    }

    private static void AssertRejected(PaymentWebhookAuthResult result, string expectedPayloadSha256)
    {
        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.False);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.PayloadSha256, Is.EqualTo(expectedPayloadSha256));
        });
    }

    private static void AssertMalformed(PaymentWebhookAuthResult result, string expectedPayloadSha256)
    {
        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(result.IsMalformedPayload, Is.True);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.PayloadSha256, Is.EqualTo(expectedPayloadSha256));
        });
    }

    private static void AssertContradictory(PaymentProviderOrderLookupResult result)
    {
        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Contradictory));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.TerminalOrderFailed));
            Assert.That(result.Outcome, Is.Not.EqualTo(PaymentProviderLookupOutcome.Voided));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.NormalizedFailureCode, Is.Null);
        });
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            _handler(request, cancellationToken);
    }

    private sealed class ThrowingHttpContent : HttpContent
    {
        private readonly Exception _exception;

        public ThrowingHttpContent(Exception exception)
        {
            _exception = exception;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(_exception);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
