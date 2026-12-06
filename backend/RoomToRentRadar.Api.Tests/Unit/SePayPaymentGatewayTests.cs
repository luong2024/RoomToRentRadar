using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using RoomToRentRadar.Infrastructure.Payments;
using RoomToRentRadar.Ports.Models.Payments;

namespace RoomToRentRadar.Api.Tests.Unit;

[TestFixture]
public sealed class SePayPaymentGatewayTests
{
    private const string MerchantId = "SP-TEST-RTRR01";
    private const string SecretKey = "spsk_test_rtrr_0123456789abcdef";
    private const string IpnSecretKey = "spsk_ipn_test_9876543210fedcba";
    private const string ReturnBaseUrl = "https://localhost";

    private static readonly Guid BookingId = new("11111111-2222-3333-4444-555555555555");
    private static readonly Guid CustomerId = new("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
    private static readonly DateTime CreatedAtUtc = new(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime ExpiresAtUtc = new(2026, 12, 1, 1, 15, 0, DateTimeKind.Utc);

    [Test]
    public void BuildCheckout_SandboxWithoutPaymentMethod_ProducesCanonicalOrderAndPrecomputedBase64HmacSignature()
    {
        var gateway = CreateGateway();

        var payload = gateway.BuildCheckout(new PaymentRequest(
            BookingId,
            CustomerId,
            "0123456789abcdef0123",
            5_000_000,
            "Thanh toan dat coc phong 1111",
            CreatedAtUtc,
            ExpiresAtUtc));

        // Independently pre-computed Base64 HMAC-SHA256 over canonical SePay signedFields order:
        // order_amount=5000000,merchant=SP-TEST-RTRR01,currency=VND,operation=PURCHASE,order_description=Thanh toan dat coc phong 1111,order_invoice_number=0123456789abcdef0123,customer_id=aaaaaaaabbbbccccddddeeeeeeeeeeee,success_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=success,error_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=error,cancel_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=cancel
        const string expectedSignature = "r0ytAeb3mLqUwvORJj0V3fIC7irsMwNsDxnrfQuyxZE=";

        Assert.Multiple(() =>
        {
            Assert.That(
                payload.CheckoutUrl.ToString(),
                Is.EqualTo("https://pay-sandbox.sepay.vn/v1/checkout/init"));
            Assert.That(
                payload.FormFields.Keys.ToArray(),
                Is.EqualTo(new[]
                {
                    "order_amount",
                    "merchant",
                    "currency",
                    "operation",
                    "order_description",
                    "order_invoice_number",
                    "customer_id",
                    "success_url",
                    "error_url",
                    "cancel_url",
                    "signature"
                }));
            Assert.That(payload.FormFields["order_amount"], Is.EqualTo("5000000"));
            Assert.That(payload.FormFields.ContainsKey("payment_method"), Is.False);
            Assert.That(payload.FormFields["signature"], Is.EqualTo(expectedSignature));
        });
    }

    [Test]
    public void BuildCheckout_ProductionWithCustomerIdAndPaymentMethod_LocksRelativeOrderAndPrecomputedSignature()
    {
        var gateway = new SePayPaymentGateway(new SePayOptions
        {
            Environment = SePayOptions.ProductionEnvironment,
            MerchantId = MerchantId,
            SecretKey = SecretKey,
            IpnSecretKey = IpnSecretKey,
            PaymentMethod = "BANK_TRANSFER",
            ReturnBaseUrl = ReturnBaseUrl
        });

        var payload = gateway.BuildCheckout(new PaymentRequest(
            BookingId,
            CustomerId,
            "inv_2026_01",
            3_000_000,
            "Deposit room",
            CreatedAtUtc,
            ExpiresAtUtc));

        // Independently pre-computed Base64 HMAC-SHA256 with BOTH customer_id and payment_method:
        // order_amount=3000000,merchant=SP-TEST-RTRR01,currency=VND,operation=PURCHASE,order_description=Deposit room,order_invoice_number=inv_2026_01,customer_id=aaaaaaaabbbbccccddddeeeeeeeeeeee,payment_method=BANK_TRANSFER,success_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=success,error_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=error,cancel_url=https://localhost/api/v1/payments/sepay/return?booking_id=11111111-2222-3333-4444-555555555555&result=cancel
        const string expectedSignature = "G9TQ617eTx8WoafSLc9wj8wi9qb+yCClxbr3auWoHLM=";

        Assert.Multiple(() =>
        {
            Assert.That(payload.CheckoutUrl.ToString(), Is.EqualTo("https://pay.sepay.vn/v1/checkout/init"));
            Assert.That(payload.FormFields["payment_method"], Is.EqualTo("BANK_TRANSFER"));
            Assert.That(
                payload.FormFields.Keys.ToArray(),
                Is.EqualTo(new[]
                {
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
                    "cancel_url",
                    "signature"
                }));
            Assert.That(payload.FormFields["signature"], Is.EqualTo(expectedSignature));
        });
    }

    [Test]
    public void TryVerifyIpn_CheckoutSecretKeyInsteadOfIpnSecretKey_RejectsWithSecretInvalid()
    {
        var gateway = CreateGateway();
        const string json = """{"notification_type":"ORDER_PAID","order":{"order_amount":50000,"order_invoice_number":"txn_1"}}""";

        var secretOnly = gateway.TryVerifySecretKey(SecretKey);
        var verified = gateway.TryVerifyIpn(SecretKey, json, out _, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(secretOnly, Is.False);
            Assert.That(verified, Is.False);
            Assert.That(isSecretValid, Is.False);
        });
    }

    [Test]
    public void Resolve_ValidatesEnvironmentPaymentMethodAndCredentials()
    {
        var missingConfig = new ConfigurationBuilder().Build();
        Assert.Multiple(() =>
        {
            Assert.That(SePayOptions.Resolve(missingConfig, isDevelopment: true).IsConfigured, Is.False);
            Assert.Throws<InvalidOperationException>(() => SePayOptions.Resolve(missingConfig, isDevelopment: false));
        });

        var missingIpnSecret = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payments:SePay:MerchantId"] = MerchantId,
                ["Payments:SePay:SecretKey"] = SecretKey,
                ["Payments:SePay:ReturnBaseUrl"] = ReturnBaseUrl
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => SePayOptions.Resolve(missingIpnSecret, isDevelopment: false));

        var invalidMethod = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payments:SePay:MerchantId"] = MerchantId,
                ["Payments:SePay:SecretKey"] = SecretKey,
                ["Payments:SePay:IpnSecretKey"] = IpnSecretKey,
                ["Payments:SePay:ReturnBaseUrl"] = ReturnBaseUrl,
                ["Payments:SePay:PaymentMethod"] = "BITCOIN"
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => SePayOptions.Resolve(invalidMethod, isDevelopment: true));

        var productionConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Payments:SePay:Environment"] = "production",
                ["Payments:SePay:MerchantId"] = MerchantId,
                ["Payments:SePay:SecretKey"] = SecretKey,
                ["Payments:SePay:IpnSecretKey"] = IpnSecretKey,
                ["Payments:SePay:ReturnBaseUrl"] = "https://api.example.com/",
                ["Payments:SePay:PaymentMethod"] = "napas_bank_transfer"
            })
            .Build();
        var resolved = SePayOptions.Resolve(productionConfig, isDevelopment: false);
        Assert.Multiple(() =>
        {
            Assert.That(resolved.IsConfigured, Is.True);
            Assert.That(resolved.IsIpnConfigured, Is.True);
            Assert.That(resolved.IsProduction, Is.True);
            Assert.That(resolved.CheckoutUrl, Is.EqualTo("https://pay.sepay.vn/v1/checkout/init"));
            Assert.That(resolved.ApiBaseUrl, Is.EqualTo("https://pgapi.sepay.vn"));
            Assert.That(resolved.ReturnBaseUrl, Is.EqualTo("https://api.example.com"));
            Assert.That(resolved.PaymentMethod, Is.EqualTo("NAPAS_BANK_TRANSFER"));
        });
    }

    [Test]
    public void TryVerifyIpn_ValidSecretAndStringAmount_ParsesIpnData()
    {
        var gateway = CreateGateway();
        const string json = """
            {
              "timestamp": 1757058220,
              "notification_type": "ORDER_PAID",
              "order": {
                "id": "ord-1",
                "order_status": "CAPTURED",
                "order_currency": "VND",
                "order_amount": "50000.00",
                "order_invoice_number": "txn_abc_123"
              },
              "transaction": {
                "id": "tx-uuid-99",
                "payment_method": "BANK_TRANSFER",
                "transaction_status": "APPROVED"
              }
            }
            """;

        var verified = gateway.TryVerifyIpn(IpnSecretKey, json, out var data, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(verified, Is.True);
            Assert.That(isSecretValid, Is.True);
            Assert.That(data.NotificationType, Is.EqualTo("ORDER_PAID"));
            Assert.That(data.TxnRef, Is.EqualTo("txn_abc_123"));
            Assert.That(data.Amount, Is.EqualTo(50_000L));
            Assert.That(data.OrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(data.ProviderTransactionId, Is.EqualTo("tx-uuid-99"));
            Assert.That(data.TransactionStatus, Is.EqualTo("APPROVED"));
        });
    }

    [Test]
    public void TryVerifyIpn_ValidSecretAndNumericAmount_ParsesIpnData()
    {
        var gateway = CreateGateway();
        const string json = """
            {
              "notification_type": "ORDER_PAID",
              "order": {
                "order_status": "CAPTURED",
                "order_currency": "VND",
                "order_amount": 3000000,
                "order_invoice_number": "txn_num_1"
              }
            }
            """;

        var verified = gateway.TryVerifyIpn(IpnSecretKey, json, out var data, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(verified, Is.True);
            Assert.That(isSecretValid, Is.True);
            Assert.That(data.TxnRef, Is.EqualTo("txn_num_1"));
            Assert.That(data.Amount, Is.EqualTo(3_000_000L));
        });
    }

    [TestCase("\"50000.50\"")]
    [TestCase("50000.25")]
    [TestCase("0")]
    [TestCase("-100")]
    public void TryVerifyIpn_InvalidOrFractionalAmount_RejectsPayloadWithSecretValid(string rawOrderAmount)
    {
        var gateway = CreateGateway();
        var json = $$"""
            {
              "notification_type": "ORDER_PAID",
              "order": {
                "order_currency": "VND",
                "order_amount": {{rawOrderAmount}},
                "order_invoice_number": "txn_1"
              }
            }
            """;

        var verified = gateway.TryVerifyIpn(IpnSecretKey, json, out _, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(verified, Is.False);
            Assert.That(isSecretValid, Is.True);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("wrong-secret")]
    public void TryVerifyIpn_MissingOrWrongSecret_RejectsWithSecretInvalid(string? providedSecret)
    {
        var gateway = CreateGateway();
        const string json = """{"notification_type":"ORDER_PAID","order":{"order_amount":50000,"order_invoice_number":"txn_1"}}""";

        var verified = gateway.TryVerifyIpn(providedSecret, json, out _, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(verified, Is.False);
            Assert.That(isSecretValid, Is.False);
        });
    }

    [Test]
    public void TryVerifyIpn_MalformedJsonWithValidSecret_RejectsWithSecretValid()
    {
        var gateway = CreateGateway();

        var verified = gateway.TryVerifyIpn(IpnSecretKey, "{not-valid-json", out _, out var isSecretValid);

        Assert.Multiple(() =>
        {
            Assert.That(verified, Is.False);
            Assert.That(isSecretValid, Is.True);
        });
    }

    [Test]
    public async Task GetOrderStatusAsync_CapturedWithDecimalStringAmount_ReturnsFoundCapturedWithBasicAuth()
    {
        HttpRequestMessage? capturedRequest = null;
        const string json = """
            {
              "data": {
                "order_id": "ord-999",
                "order_invoice_number": "txn_captured_1",
                "order_status": "CAPTURED",
                "order_amount": "300000.00",
                "transactions": [
                  {
                    "id": "tx-approved-42",
                    "transaction_status": "APPROVED"
                  }
                ]
              }
            }
            """;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(request =>
        {
            capturedRequest = request;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }));
        var gateway = new SePayPaymentGateway(CreateOptions(), new StubHttpClientFactory(httpClient));

        var result = await gateway.GetOrderStatusAsync("txn_captured_1", CancellationToken.None);

        var expectedAuth = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{MerchantId}:{SecretKey}"));
        Assert.Multiple(() =>
        {
            Assert.That(capturedRequest, Is.Not.Null);
            Assert.That(
                capturedRequest!.RequestUri?.ToString(),
                Is.EqualTo("https://pgapi-sandbox.sepay.vn/v1/order/detail/txn_captured_1"));
            Assert.That(capturedRequest.Headers.Authorization?.Scheme, Is.EqualTo("Basic"));
            Assert.That(capturedRequest.Headers.Authorization?.Parameter, Is.EqualTo(expectedAuth));
            Assert.That(result.Outcome, Is.EqualTo(PaymentOrderStatusOutcome.Found));
            Assert.That(result.Status, Is.Not.Null);
            Assert.That(result.Status!.TxnRef, Is.EqualTo("txn_captured_1"));
            Assert.That(result.Status.Amount, Is.EqualTo(300_000L));
            Assert.That(result.Status.IsCaptured, Is.True);
            Assert.That(result.Status.ProviderTransactionId, Is.EqualTo("tx-approved-42"));
        });
    }

    [Test]
    public async Task GetOrderStatusAsync_PendingOrder_ReturnsFoundNotCaptured()
    {
        const string json = """
            {
              "data": {
                "order_id": "ord-100",
                "order_invoice_number": "txn_pending_1",
                "order_status": "PENDING",
                "order_amount": 500000
              }
            }
            """;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));
        var gateway = new SePayPaymentGateway(CreateOptions(), new StubHttpClientFactory(httpClient));

        var result = await gateway.GetOrderStatusAsync("txn_pending_1", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentOrderStatusOutcome.Found));
            Assert.That(result.Status, Is.Not.Null);
            Assert.That(result.Status!.IsCaptured, Is.False);
            Assert.That(result.Status.Amount, Is.EqualTo(500_000L));
            Assert.That(result.Status.ProviderTransactionId, Is.EqualTo("ord-100"));
        });
    }

    [Test]
    public async Task GetOrderStatusAsync_NotFound_ReturnsNotFoundOutcome()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound)));
        var gateway = new SePayPaymentGateway(CreateOptions(), new StubHttpClientFactory(httpClient));

        var result = await gateway.GetOrderStatusAsync("txn_missing", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentOrderStatusOutcome.NotFound));
            Assert.That(result.Status, Is.Null);
        });
    }

    [Test]
    public async Task GetOrderStatusAsync_ServerError_ReturnsProviderErrorOutcome()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var gateway = new SePayPaymentGateway(CreateOptions(), new StubHttpClientFactory(httpClient));

        var result = await gateway.GetOrderStatusAsync("txn_err", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentOrderStatusOutcome.ProviderError));
            Assert.That(result.Status, Is.Null);
        });
    }

    [Test]
    public async Task GetOrderStatusAsync_UnconfiguredGateway_ReturnsUnconfiguredWithoutHttpCall()
    {
        var called = false;
        using var httpClient = new HttpClient(new StubHttpMessageHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));
        var gateway = new SePayPaymentGateway(new SePayOptions(), new StubHttpClientFactory(httpClient));

        var result = await gateway.GetOrderStatusAsync("txn_unconfigured", CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentOrderStatusOutcome.Unconfigured));
            Assert.That(result.Status, Is.Null);
            Assert.That(called, Is.False);
        });
    }

    private static SePayOptions CreateOptions() => new()
    {
        Environment = SePayOptions.SandboxEnvironment,
        MerchantId = MerchantId,
        SecretKey = SecretKey,
        IpnSecretKey = IpnSecretKey,
        ReturnBaseUrl = ReturnBaseUrl
    };

    private static SePayPaymentGateway CreateGateway() => new(CreateOptions());

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
