using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RoomToRentRadar.Adapters.Outbound.Payments;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Outbound;

namespace RoomToRentRadar.Adapters.Tests.Payments;

[TestFixture]
public sealed class MoMoSandboxPaymentGatewayTests
{
    private const string TestPartnerCode = "MOMO_SANDBOX_PARTNER";
    private const string TestAccessKey = "SANDBOX_ACCESS_KEY_123";
    private const string TestSecretKey = "SANDBOX_SECRET_KEY_DO_NOT_LOG_987654";

    private sealed class CapturingHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastRequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await handler(request, cancellationToken);
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private static DepositPaymentOptions CreateValidSandboxOptions() =>
        new()
        {
            Enabled = true,
            Provider = DepositPaymentOptions.MoMoProvider,
            Environment = DepositPaymentOptions.SandboxEnvironment,
            PartnerCode = TestPartnerCode,
            AccessKey = TestAccessKey,
            SecretKey = TestSecretKey,
            CreatePaymentUrl = DepositPaymentOptions.DefaultMoMoSandboxCreateUrl,
            QueryTransactionUrl = DepositPaymentOptions.DefaultMoMoSandboxQueryUrl,
            RedirectUrl = "https://sandbox.roomtorentradar.local/payments/return",
            IpnUrl = "https://sandbox.roomtorentradar.local/api/v1/payments/momo/webhook",
            GatewayTimeoutSeconds = 5
        };

    [Test]
    public void Validator_ProductionEnvironmentOrProductionHost_FailsValidation()
    {
        var validator = new DepositPaymentOptionsValidator();

        var prodEnv = CreateValidSandboxOptions();
        prodEnv.Environment = "Production";

        var prodCreateUrl = CreateValidSandboxOptions();
        prodCreateUrl.CreatePaymentUrl = "https://payment.momo.vn/v2/gateway/api/create";

        var prodQueryUrl = CreateValidSandboxOptions();
        prodQueryUrl.QueryTransactionUrl = "https://payment.momo.vn/v2/gateway/api/query";

        var httpUrl = CreateValidSandboxOptions();
        httpUrl.CreatePaymentUrl = "http://test-payment.momo.vn/v2/gateway/api/create";

        Assert.Multiple(() =>
        {
            Assert.That(validator.Validate(null, prodEnv).Failed, Is.True);
            Assert.That(validator.Validate(null, prodCreateUrl).Failed, Is.True);
            Assert.That(validator.Validate(null, prodQueryUrl).Failed, Is.True);
            Assert.That(validator.Validate(null, httpUrl).Failed, Is.True);
            Assert.That(validator.Validate(null, CreateValidSandboxOptions()).Succeeded, Is.True);
        });
    }

    [Test]
    public async Task CreatePaymentAsync_ValidSandboxResponse_SignsCorrectlyReturnsPayUrlAndNeverLogsSecrets()
    {
        var options = CreateValidSandboxOptions();
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        var handler = new CapturingHttpMessageHandler((req, _) =>
        {
            var responseJson = JsonSerializer.Serialize(new
            {
                partnerCode = TestPartnerCode,
                orderId = "DEP20261216100000ABC123",
                requestId = "DEP20261216100000ABC123",
                amount = 1500000L,
                responseTime = 1797415200000L,
                message = "Successful.",
                resultCode = 0,
                payUrl = "https://test-payment.momo.vn/v2/gateway/pay?t=sandbox-token"
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            });
        });

        using var httpClient = new HttpClient(handler);
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var result = await gateway.CreatePaymentAsync(new GatewayCreatePaymentRequest(
            Guid.NewGuid(),
            "DEP20261216100000ABC123",
            1_500_000m,
            "VND",
            "Room deposit DEP20261216100000ABC123",
            DateTimeOffset.UtcNow.AddMinutes(15)));

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(GatewayCreateOutcome.Created));
            Assert.That(result.PaymentUrl, Is.EqualTo("https://test-payment.momo.vn/v2/gateway/pay?t=sandbox-token"));
            Assert.That(handler.LastRequest!.RequestUri!.Host, Is.EqualTo("test-payment.momo.vn"));
            Assert.That(logger.Messages.All(m => !m.Contains(TestSecretKey, StringComparison.Ordinal)), Is.True);
            Assert.That(logger.Messages.All(m => !m.Contains(TestAccessKey, StringComparison.Ordinal)), Is.True);
        });

        using var sentDoc = JsonDocument.Parse(handler.LastRequestBody!);
        var sentSig = sentDoc.RootElement.GetProperty("signature").GetString();
        var expectedRaw = MoMoSandboxPaymentGateway.BuildCreateRawSignature(
            TestAccessKey,
            1_500_000L,
            string.Empty,
            options.IpnUrl,
            "DEP20261216100000ABC123",
            "Room deposit DEP20261216100000ABC123",
            TestPartnerCode,
            options.RedirectUrl,
            "DEP20261216100000ABC123",
            MoMoSandboxPaymentGateway.CaptureWalletRequestType);
        var expectedSig = MoMoSandboxPaymentGateway.ComputeHmacSha256Hex(expectedRaw, TestSecretKey);
        Assert.That(sentSig, Is.EqualTo(expectedSig));
    }

    [Test]
    public void CreatePaymentAsync_ProductionUrlInjected_ThrowsSandboxEndpointViolation()
    {
        var options = CreateValidSandboxOptions();
        options.CreatePaymentUrl = "https://payment.momo.vn/v2/gateway/api/create";
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        var handler = new CapturingHttpMessageHandler((_, _) => throw new AssertionException("HTTP call must never be sent to Production endpoint."));
        using var httpClient = new HttpClient(handler);
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var ex = Assert.ThrowsAsync<DepositGatewayUnavailableException>(() =>
            gateway.CreatePaymentAsync(new GatewayCreatePaymentRequest(
                Guid.NewGuid(), "DEP001", 1_000_000m, "VND", "Deposit", DateTimeOffset.UtcNow.AddMinutes(15))));

        Assert.That(ex!.Code, Is.EqualTo("sandbox_endpoint_violation"));
    }

    [Test]
    public async Task CreatePaymentAsync_HttpTimeout_ReturnsUncertainOrTimeoutNotDefiniteRejection()
    {
        var options = CreateValidSandboxOptions();
        options.GatewayTimeoutSeconds = 1;
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        var handler = new CapturingHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var result = await gateway.CreatePaymentAsync(new GatewayCreatePaymentRequest(
            Guid.NewGuid(), "DEP_TIMEOUT", 1_000_000m, "VND", "Deposit", DateTimeOffset.UtcNow.AddMinutes(15)));

        Assert.That(result.Outcome, Is.EqualTo(GatewayCreateOutcome.UncertainOrTimeout));
        Assert.That(result.FailureCode, Is.EqualTo("gateway_timeout"));
    }

    [Test]
    public void VerifyAndParseWebhook_ValidMoMoV2IpnSignature_ReturnsVerifiedEvent()
    {
        var options = CreateValidSandboxOptions();
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        using var httpClient = new HttpClient();
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var rawSig = MoMoSandboxPaymentGateway.BuildIpnRawSignature(
            accessKey: TestAccessKey,
            amount: 1_500_000L,
            extraData: "",
            message: "Successful.",
            orderId: "DEP_ORDER_1",
            orderInfo: "Room deposit",
            orderType: "momo_wallet",
            partnerCode: TestPartnerCode,
            payType: "qr",
            requestId: "DEP_ORDER_1",
            responseTime: 1797415300000L,
            resultCode: 0,
            transId: 9876543210L);
        var sig = MoMoSandboxPaymentGateway.ComputeHmacSha256Hex(rawSig, TestSecretKey);

        var body = JsonSerializer.Serialize(new
        {
            partnerCode = TestPartnerCode,
            orderId = "DEP_ORDER_1",
            requestId = "DEP_ORDER_1",
            amount = 1_500_000L,
            orderInfo = "Room deposit",
            orderType = "momo_wallet",
            transId = 9876543210L,
            resultCode = 0,
            message = "Successful.",
            payType = "qr",
            responseTime = 1797415300000L,
            extraData = "",
            signature = sig
        });

        var result = gateway.VerifyAndParseWebhook(new GatewayWebhookPayload(body, new Dictionary<string, string>()));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.True);
            Assert.That(result.Event!.TransactionCode, Is.EqualTo("DEP_ORDER_1"));
            Assert.That(result.Event.ProviderTransactionId, Is.EqualTo("9876543210"));
            Assert.That(result.Event.Amount, Is.EqualTo(1_500_000m));
            Assert.That(result.Event.Currency, Is.EqualTo("VND"));
            Assert.That(result.Event.State, Is.EqualTo(GatewayTransactionState.Succeeded));
            Assert.That(result.Event.EventKey, Is.EqualTo("momo:DEP_ORDER_1:9876543210:0"));
        });
    }

    [Test]
    public void VerifyAndParseWebhook_TamperedAmountOrBadSignature_FailsSignatureVerification()
    {
        var options = CreateValidSandboxOptions();
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        using var httpClient = new HttpClient();
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var rawSig = MoMoSandboxPaymentGateway.BuildIpnRawSignature(
            TestAccessKey, 1_500_000L, "", "Successful.", "DEP_ORDER_1", "Room deposit",
            "momo_wallet", TestPartnerCode, "qr", "DEP_ORDER_1", 1797415300000L, 0, 9876543210L);
        var sig = MoMoSandboxPaymentGateway.ComputeHmacSha256Hex(rawSig, TestSecretKey);

        // Tamper amount after signing.
        var tamperedBody = JsonSerializer.Serialize(new
        {
            partnerCode = TestPartnerCode,
            orderId = "DEP_ORDER_1",
            requestId = "DEP_ORDER_1",
            amount = 1000L,
            orderInfo = "Room deposit",
            orderType = "momo_wallet",
            transId = 9876543210L,
            resultCode = 0,
            message = "Successful.",
            payType = "qr",
            responseTime = 1797415300000L,
            extraData = "",
            signature = sig
        });

        var result = gateway.VerifyAndParseWebhook(new GatewayWebhookPayload(tamperedBody, new Dictionary<string, string>()));

        Assert.Multiple(() =>
        {
            Assert.That(result.IsValid, Is.False);
            Assert.That(result.IsSignatureValid, Is.False);
            Assert.That(result.RejectionCode, Is.EqualTo("invalid_webhook_signature"));
            Assert.That(logger.Messages.All(m => !m.Contains(TestSecretKey, StringComparison.Ordinal)), Is.True);
        });
    }

    [TestCase(0, GatewayTransactionState.Succeeded)]
    [TestCase(1000, GatewayTransactionState.Pending)]
    [TestCase(7000, GatewayTransactionState.Pending)]
    [TestCase(7002, GatewayTransactionState.Pending)]
    [TestCase(9000, GatewayTransactionState.Pending)]
    [TestCase(1005, GatewayTransactionState.Expired)]
    [TestCase(1006, GatewayTransactionState.Failed)]
    [TestCase(42, GatewayTransactionState.NotFound)]
    [TestCase(10, GatewayTransactionState.UncertainOrTimeout)]
    [TestCase(99, GatewayTransactionState.UncertainOrTimeout)]
    public void MapMoMoResultCode_MapsOfficialCodesAccurately(int resultCode, GatewayTransactionState expected)
    {
        Assert.That(MoMoSandboxPaymentGateway.MapMoMoResultCode(resultCode), Is.EqualTo(expected));
    }

    [Test]
    public async Task QueryTransactionAsync_ValidResponse_ReturnsMappedSuccessResult()
    {
        var options = CreateValidSandboxOptions();
        var logger = new CapturingLogger<MoMoSandboxPaymentGateway>();
        var handler = new CapturingHttpMessageHandler((_, _) =>
        {
            var responseJson = JsonSerializer.Serialize(new
            {
                partnerCode = TestPartnerCode,
                orderId = "DEP_QUERY_1",
                requestId = "req-1",
                extraData = "",
                amount = 2_000_000L,
                transId = 555666777L,
                payType = "webApp",
                resultCode = 0,
                message = "Successful.",
                responseTime = 1797415400000L
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            });
        });

        using var httpClient = new HttpClient(handler);
        var gateway = new MoMoSandboxPaymentGateway(httpClient, Options.Create(options), logger);

        var result = await gateway.QueryTransactionAsync(
            new GatewayQueryTransactionRequest("DEP_QUERY_1", "DEP_QUERY_1", 2_000_000m, "VND"));

        Assert.Multiple(() =>
        {
            Assert.That(result.State, Is.EqualTo(GatewayTransactionState.Succeeded));
            Assert.That(result.ProviderTransactionId, Is.EqualTo("555666777"));
            Assert.That(result.VerifiedAmount, Is.EqualTo(2_000_000m));
            Assert.That(result.VerifiedCurrency, Is.EqualTo("VND"));
            Assert.That(handler.LastRequest!.RequestUri!.Host, Is.EqualTo("test-payment.momo.vn"));
        });
    }
}
