using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Mocks;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadarUnitTests.Infrastructure;

[TestFixture]
public sealed class MockPaymentProviderAdapterTests
{
    private const string PaymentOrderId = "0123456789abcdef0123456789abcdef";
    private const string ProviderOrderRef = "RTR-0123456789ab-A1";
    private const string SecondAttemptProviderOrderRef = "RTR-0123456789ab-A2";
    private const string LocalReturnUrlString =
        "http://localhost:5000/api/payments/return?orderId=0123456789abcdef0123456789abcdef";
    private const string HttpsReturnUrlString =
        "https://example.test/api/payments/return?orderId=0123456789abcdef0123456789abcdef";
    private const string IpnSecretKey = "ipn-secret-test";
    private const string OrderPaidNotificationId =
        "a4f6fbc89af0b5829f9c2cfdae38682de7c14fbbf35dbafc8d6a5dbe5125a05f";
    private const string TransactionVoidNotificationId =
        "856047df289ec09b2cfbf906f67dab57887321d31fb242626bed7b149536ade0";
    private const string EmptySha256 = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";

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
        "cancel_url"
    ];

    [Test]
    public void Constructor_NullDependencies_ThrowArgumentNullException()
    {
        var store = new MockPaymentScenarioStore();
        var settings = new PaymentSettings();

        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentNullException>(() => new MockPaymentProviderAdapter(null!, store));
            Assert.Throws<ArgumentNullException>(() => new MockPaymentProviderAdapter(settings, null!));
        });
    }

    [Test]
    public void Provider_MockAdapter_ReturnsMockAndNotSepayGateway()
    {
        var adapter = CreateAdapter(out _);

        Assert.Multiple(() =>
        {
            Assert.That(adapter.Provider, Is.EqualTo(PaymentProvider.Mock));
            Assert.That(adapter.Provider, Is.Not.EqualTo(PaymentProvider.SepayGateway));
        });
    }

    [Test]
    public void BuildSignedCheckoutForm_LocalHttpReturnUrl_ReturnsMockFieldsWithoutSignature()
    {
        var adapter = CreateAdapter(out _);

        var form = adapter.BuildSignedCheckoutForm(CreateCheckoutRequest());

        Assert.Multiple(() =>
        {
            Assert.That(form.FormActionUrl, Is.EqualTo(new Uri(LocalReturnUrlString)));
            Assert.That(form.FormActionOrigin, Is.EqualTo("http://localhost:5000"));
            Assert.That(form.FormFields.Keys.ToArray(), Is.EqualTo(ExpectedCheckoutFieldOrder));
            Assert.That(form.FormFields.Count, Is.EqualTo(ExpectedCheckoutFieldOrder.Length));
            Assert.That(form.FormFields["order_amount"], Is.EqualTo("2000000"));
            Assert.That(form.FormFields["merchant"], Is.EqualTo("MOCK"));
            Assert.That(form.FormFields["currency"], Is.EqualTo("VND"));
            Assert.That(form.FormFields["operation"], Is.EqualTo("PURCHASE"));
            Assert.That(
                form.FormFields["order_description"],
                Is.EqualTo($"RoomToRentRadar mock deposit {ProviderOrderRef}"));
            Assert.That(form.FormFields["order_invoice_number"], Is.EqualTo(ProviderOrderRef));
            Assert.That(form.FormFields["success_url"], Is.EqualTo(LocalReturnUrlString));
            Assert.That(form.FormFields["error_url"], Is.EqualTo(LocalReturnUrlString));
            Assert.That(form.FormFields["cancel_url"], Is.EqualTo(LocalReturnUrlString));
            Assert.That(form.FormFields.ContainsKey("signature"), Is.False);
        });
    }

    [Test]
    public void BuildSignedCheckoutForm_HttpsReturnUrl_PreservesOriginAndCallbackUrls()
    {
        var adapter = CreateAdapter(out _);
        var returnUrl = new Uri(HttpsReturnUrlString);

        var form = adapter.BuildSignedCheckoutForm(CreateCheckoutRequest(returnUrl));

        Assert.Multiple(() =>
        {
            Assert.That(form.FormActionUrl, Is.EqualTo(returnUrl));
            Assert.That(form.FormActionOrigin, Is.EqualTo("https://example.test"));
            Assert.That(form.FormFields["success_url"], Is.EqualTo(HttpsReturnUrlString));
            Assert.That(form.FormFields["error_url"], Is.EqualTo(HttpsReturnUrlString));
            Assert.That(form.FormFields["cancel_url"], Is.EqualTo(HttpsReturnUrlString));
        });
    }

    [Test]
    public void BuildSignedCheckoutForm_WhitespacePaddedReference_TrimsReferenceInFields()
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { ProviderOrderRef = $"  {ProviderOrderRef}  " };

        var form = adapter.BuildSignedCheckoutForm(request);

        Assert.Multiple(() =>
        {
            Assert.That(form.FormFields["order_invoice_number"], Is.EqualTo(ProviderOrderRef));
            Assert.That(
                form.FormFields["order_description"],
                Is.EqualTo($"RoomToRentRadar mock deposit {ProviderOrderRef}"));
        });
    }

    [TestCase(0L)]
    [TestCase(-1L)]
    public void BuildSignedCheckoutForm_NonPositiveAmount_ThrowsValidationFailed(long amountVnd)
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { AmountVnd = amountVnd };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [Test]
    public void BuildSignedCheckoutForm_InvalidCurrency_ThrowsValidationFailed()
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { Currency = (PaymentCurrency)99 };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void BuildSignedCheckoutForm_NonPositiveAttemptNumber_ThrowsValidationFailed(int attemptNumber)
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { AttemptNumber = attemptNumber };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void BuildSignedCheckoutForm_BlankProviderOrderRef_ThrowsValidationFailed(string providerOrderRef)
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { ProviderOrderRef = providerOrderRef };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void BuildSignedCheckoutForm_BlankPaymentOrderId_ThrowsValidationFailed(string paymentOrderId)
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { PaymentOrderId = paymentOrderId };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [Test]
    public void BuildSignedCheckoutForm_RelativeReturnUrl_ThrowsValidationFailed()
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with
        {
            ReturnUrl = new Uri("/api/payments/return", UriKind.Relative)
        };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [TestCase("ftp://example.test/api/payments/return")]
    [TestCase("file:///C:/payments/return")]
    public void BuildSignedCheckoutForm_UnsupportedReturnUrlScheme_ThrowsValidationFailed(string returnUrl)
    {
        var adapter = CreateAdapter(out _);
        var request = CreateCheckoutRequest() with { ReturnUrl = new Uri(returnUrl) };

        AssertValidationFailed(() => adapter.BuildSignedCheckoutForm(request));
    }

    [Test]
    public void BuildSignedCheckoutForm_NullRequest_ThrowsArgumentNullException()
    {
        var adapter = CreateAdapter(out _);

        Assert.Throws<ArgumentNullException>(() => adapter.BuildSignedCheckoutForm(null!));
    }

    [Test]
    public async Task LookupOrderAsync_UnregisteredReference_ReturnsDeterministicPendingDefault()
    {
        var adapter = CreateAdapter(out _);

        var first = await adapter.LookupOrderAsync($"  {ProviderOrderRef}  ");
        var second = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(first));
            Assert.That(first.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(first.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(first.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
            Assert.That(first.ProviderTransactionStatus, Is.Null);
            Assert.That(first.ProviderInternalOrderId, Is.Null);
            Assert.That(first.ProviderTransactionRef, Is.Null);
            Assert.That(first.ReportedAmountRaw, Is.Null);
            Assert.That(first.ReportedCurrency, Is.Null);
            Assert.That(first.NormalizedFailureCode, Is.Null);
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedFixture_ReturnsStableCapturedFields()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000);

        var first = await adapter.LookupOrderAsync(ProviderOrderRef);
        var second = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(first));
            Assert.That(first.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(first.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(first.ReportedAmountRaw, Is.EqualTo("2000000"));
            Assert.That(first.ReportedCurrency, Is.EqualTo("VND"));
            Assert.That(first.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(first.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(first.ProviderTransactionRef, Is.EqualTo("MOCK-TX-RTR-0123456789ab-A1"));
            Assert.That(first.ProviderInternalOrderId, Is.Null);
            Assert.That(first.NormalizedFailureCode, Is.Null);
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedFixturesForDifferentAttempts_ReturnDistinctTransactionReferences()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000);
        store.SetCaptured(SecondAttemptProviderOrderRef, 2_000_000);

        var firstAttempt = await adapter.LookupOrderAsync(ProviderOrderRef);
        var secondAttempt = await adapter.LookupOrderAsync(SecondAttemptProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(firstAttempt.ProviderTransactionRef, Is.EqualTo($"MOCK-TX-{ProviderOrderRef}"));
            Assert.That(
                secondAttempt.ProviderTransactionRef,
                Is.EqualTo($"MOCK-TX-{SecondAttemptProviderOrderRef}"));
            Assert.That(
                firstAttempt.ProviderTransactionRef,
                Is.Not.EqualTo(secondAttempt.ProviderTransactionRef));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedFixtureWithWrongCurrency_ReturnsReportedCurrencyVerbatim()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000, currency: "USD");

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("2000000"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("USD"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CapturedFixtureWithMismatchedAmount_ReturnsReportedAmountVerbatim()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 1_999_999);

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("1999999"));
            Assert.That(result.ReportedCurrency, Is.EqualTo("VND"));
        });
    }

    [Test]
    public async Task LookupOrderAsync_CustomScenario_ReturnsExactFieldsAndCanBeReplaced()
    {
        var adapter = CreateAdapter(out var store);
        store.SetScenario(
            ProviderOrderRef,
            new MockPaymentScenario(
                PaymentProviderLookupOutcome.Captured,
                ReportedAmountRaw: "2500000",
                ReportedCurrency: "USD",
                ProviderTransactionRef: "CUSTOM-TX-1",
                ProviderOrderStatus: "CAPTURED",
                ProviderTransactionStatus: "APPROVED",
                ProviderInternalOrderId: "INTERNAL-ORDER-1",
                NormalizedFailureCode: "CUSTOM_CODE"));

        var first = await adapter.LookupOrderAsync(ProviderOrderRef);
        store.SetScenario(
            ProviderOrderRef,
            new MockPaymentScenario(
                PaymentProviderLookupOutcome.Voided,
                ProviderOrderStatus: "VOIDED",
                ProviderTransactionStatus: "VOIDED",
                NormalizedFailureCode: "TRANSACTION_VOID"));
        var second = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(first.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(first.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(first.ReportedAmountRaw, Is.EqualTo("2500000"));
            Assert.That(first.ReportedCurrency, Is.EqualTo("USD"));
            Assert.That(first.ProviderTransactionRef, Is.EqualTo("CUSTOM-TX-1"));
            Assert.That(first.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(first.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(first.ProviderInternalOrderId, Is.EqualTo("INTERNAL-ORDER-1"));
            Assert.That(first.NormalizedFailureCode, Is.EqualTo("CUSTOM_CODE"));
            Assert.That(second.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Voided));
            Assert.That(second.ProviderOrderStatus, Is.EqualTo("VOIDED"));
            Assert.That(second.ProviderTransactionStatus, Is.EqualTo("VOIDED"));
            Assert.That(second.ProviderTransactionRef, Is.Null);
            Assert.That(second.ReportedAmountRaw, Is.Null);
            Assert.That(second.ReportedCurrency, Is.Null);
            Assert.That(second.NormalizedFailureCode, Is.EqualTo("TRANSACTION_VOID"));
        });
    }

    [TestCase(PaymentProviderLookupOutcome.NotFoundAtProvider, null, null, null)]
    [TestCase(PaymentProviderLookupOutcome.Pending, "AUTHENTICATION_NOT_NEEDED", null, null)]
    [TestCase(PaymentProviderLookupOutcome.TerminalAttemptFailed, "CANCELLED", null, "ORDER_CANCELLED")]
    [TestCase(PaymentProviderLookupOutcome.TerminalOrderFailed, "FAILED", null, "ORDER_FAILED")]
    [TestCase(PaymentProviderLookupOutcome.Voided, "VOIDED", "VOIDED", "TRANSACTION_VOID")]
    public async Task LookupOrderAsync_SetOutcomeFixture_ReturnsExpectedDefaults(
        PaymentProviderLookupOutcome outcome,
        string? expectedOrderStatus,
        string? expectedTransactionStatus,
        string? expectedFailureCode)
    {
        var adapter = CreateAdapter(out var store);
        store.SetOutcome(ProviderOrderRef, outcome);

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(outcome));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo(expectedOrderStatus));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo(expectedTransactionStatus));
            Assert.That(result.ProviderInternalOrderId, Is.Null);
            Assert.That(result.ProviderTransactionRef, Is.Null);
            Assert.That(result.ReportedAmountRaw, Is.Null);
            Assert.That(result.ReportedCurrency, Is.Null);
            Assert.That(result.NormalizedFailureCode, Is.EqualTo(expectedFailureCode));
        });
    }

    [Test]
    public async Task LookupOrderAsync_ContradictoryFixture_ReturnsCapturedApprovedWithMockTransactionReference()
    {
        var adapter = CreateAdapter(out var store);
        store.SetOutcome(ProviderOrderRef, PaymentProviderLookupOutcome.Contradictory);

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Contradictory));
            Assert.That(result.ProviderOrderRef, Is.EqualTo(ProviderOrderRef));
            Assert.That(result.ProviderOrderStatus, Is.EqualTo("CAPTURED"));
            Assert.That(result.ProviderTransactionStatus, Is.EqualTo("APPROVED"));
            Assert.That(result.ProviderTransactionRef, Is.EqualTo($"MOCK-TX-{ProviderOrderRef}"));
            Assert.That(result.ProviderInternalOrderId, Is.Null);
            Assert.That(result.ReportedAmountRaw, Is.Null);
            Assert.That(result.ReportedCurrency, Is.Null);
            Assert.That(result.NormalizedFailureCode, Is.Null);
        });
    }

    [Test]
    public void SetOutcome_Captured_ThrowsArgumentException()
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetOutcome(ProviderOrderRef, PaymentProviderLookupOutcome.Captured));

        Assert.That(exception!.ParamName, Is.EqualTo("outcome"));
    }

    [Test]
    public void SetOutcome_UndefinedOutcome_ThrowsArgumentException()
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetOutcome(ProviderOrderRef, (PaymentProviderLookupOutcome)99));

        Assert.That(exception!.ParamName, Is.EqualTo("outcome"));
    }

    [Test]
    public async Task LookupOrderAsync_UnavailableFixture_ThrowsPaymentProviderUnavailableException()
    {
        var adapter = CreateAdapter(out var store);
        store.SetUnavailable(ProviderOrderRef);

        var exception = Assert.ThrowsAsync<PaymentProviderUnavailableException>(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef));

        Assert.That(exception!.Message, Is.EqualTo(
            "The mock payment provider is configured to simulate an outage."));
        await Task.CompletedTask;
    }

    [Test]
    public async Task Store_SetUnavailableAfterScenario_OverridesScenario()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000);
        store.SetUnavailable(ProviderOrderRef);

        var exception = Assert.ThrowsAsync<PaymentProviderUnavailableException>(
            async () => await adapter.LookupOrderAsync(ProviderOrderRef));

        Assert.That(exception, Is.Not.Null);
        await Task.CompletedTask;
    }

    [Test]
    public async Task Store_SetCapturedAfterUnavailable_ClearsUnavailableMarker()
    {
        var adapter = CreateAdapter(out var store);
        store.SetUnavailable(ProviderOrderRef);
        store.SetCaptured(ProviderOrderRef, 2_000_000);

        var result = await adapter.LookupOrderAsync(ProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(result.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Captured));
            Assert.That(result.ReportedAmountRaw, Is.EqualTo("2000000"));
        });
    }

    [Test]
    public async Task Store_Clear_ResetsScenariosAndUnavailableMarkersToDefaultPending()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000);
        store.SetUnavailable(SecondAttemptProviderOrderRef);

        store.Clear();

        var clearedScenario = await adapter.LookupOrderAsync(ProviderOrderRef);
        var clearedUnavailable = await adapter.LookupOrderAsync(SecondAttemptProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(clearedScenario.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(clearedScenario.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
            Assert.That(clearedScenario.ReportedAmountRaw, Is.Null);
            Assert.That(clearedUnavailable.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(clearedUnavailable.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
        });
    }

    [Test]
    public async Task Store_FreshInstances_DoNotShareScenarioState()
    {
        var firstAdapter = CreateAdapter(out var firstStore);
        firstStore.SetCaptured(ProviderOrderRef, 2_000_000);
        firstStore.SetUnavailable(SecondAttemptProviderOrderRef);
        var secondAdapter = CreateAdapter(out _);

        var secondStoreScenario = await secondAdapter.LookupOrderAsync(ProviderOrderRef);
        var secondStoreUnavailable = await secondAdapter.LookupOrderAsync(SecondAttemptProviderOrderRef);

        Assert.Multiple(() =>
        {
            Assert.That(secondStoreScenario.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(secondStoreScenario.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
            Assert.That(secondStoreUnavailable.Outcome, Is.EqualTo(PaymentProviderLookupOutcome.Pending));
            Assert.That(secondStoreUnavailable.ProviderOrderStatus, Is.EqualTo("AUTHENTICATION_NOT_NEEDED"));
        });
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Store_SetScenario_BlankReference_ThrowsArgumentException(string providerOrderRef)
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetScenario(providerOrderRef, new MockPaymentScenario(PaymentProviderLookupOutcome.Pending)));

        Assert.That(exception!.ParamName, Is.EqualTo("providerOrderRef"));
    }

    [Test]
    public void Store_SetScenario_NullScenario_ThrowsArgumentNullException()
    {
        var store = new MockPaymentScenarioStore();

        Assert.Throws<ArgumentNullException>(() => store.SetScenario(ProviderOrderRef, null!));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Store_SetCaptured_BlankReference_ThrowsArgumentException(string providerOrderRef)
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetCaptured(providerOrderRef, 2_000_000));

        Assert.That(exception!.ParamName, Is.EqualTo("providerOrderRef"));
    }

    [TestCase(0L)]
    [TestCase(-1L)]
    public void Store_SetCaptured_NonPositiveAmount_ThrowsArgumentOutOfRangeException(long amountVnd)
    {
        var store = new MockPaymentScenarioStore();

        Assert.Throws<ArgumentOutOfRangeException>(() => store.SetCaptured(ProviderOrderRef, amountVnd));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Store_SetCaptured_BlankCurrency_ThrowsArgumentException(string currency)
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetCaptured(ProviderOrderRef, 2_000_000, currency));

        Assert.That(exception!.ParamName, Is.EqualTo("currency"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Store_SetOutcome_BlankReference_ThrowsArgumentException(string providerOrderRef)
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(
            () => store.SetOutcome(providerOrderRef, PaymentProviderLookupOutcome.Pending));

        Assert.That(exception!.ParamName, Is.EqualTo("providerOrderRef"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public void Store_SetUnavailable_BlankReference_ThrowsArgumentException(string providerOrderRef)
    {
        var store = new MockPaymentScenarioStore();

        var exception = Assert.Throws<ArgumentException>(() => store.SetUnavailable(providerOrderRef));

        Assert.That(exception!.ParamName, Is.EqualTo("providerOrderRef"));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task LookupOrderAsync_BlankProviderOrderRef_ThrowsArgumentException(string providerOrderRef)
    {
        var adapter = CreateAdapter(out _);

        var exception = Assert.ThrowsAsync<ArgumentException>(
            async () => await adapter.LookupOrderAsync(providerOrderRef));

        Assert.That(exception!.ParamName, Is.EqualTo("providerOrderRef"));
        await Task.CompletedTask;
    }

    [Test]
    public async Task LookupOrderAsync_CancelledToken_ReturnsCanceledTask()
    {
        var adapter = CreateAdapter(out var store);
        store.SetCaptured(ProviderOrderRef, 2_000_000);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var task = adapter.LookupOrderAsync(ProviderOrderRef, cts.Token);

        Assert.That(task.IsCanceled, Is.True);
        Assert.CatchAsync<OperationCanceledException>(async () => await task);
        await Task.CompletedTask;
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ValidSignedOrderPaidBody_MatchesSepayAdapterNormalization()
    {
        var settings = CreateIpnSettings();
        var mockAdapter = CreateAdapter(out _, settings);
        var sepayAdapter = new SepayPaymentGatewayAdapter(
            new HttpClient(new UnusedHttpMessageHandler()),
            settings);
        var body = Encoding.UTF8.GetBytes(CreateSensitiveOrderPaidPayload().ToJsonString());

        var mockResult = mockAdapter.AuthenticateAndNormalizeWebhook(body, IpnSecretKey);
        var sepayResult = sepayAdapter.AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        var payload = mockResult.NormalizedPayload;
        Assert.That(payload, Is.Not.Null);
        var serialized = JsonSerializer.Serialize(payload);
        Assert.Multiple(() =>
        {
            Assert.That(mockResult, Is.EqualTo(sepayResult));
            Assert.That(mockResult.IsAuthenticated, Is.True);
            Assert.That(mockResult.IsMalformedPayload, Is.False);
            Assert.That(mockResult.PayloadSha256, Is.EqualTo(Sha256Hex(body)));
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
                         "SEPAY-ORDER-1",
                         "SEPAY-TX-1",
                         "private-order-description",
                         "2026-12-22T10:00:00+07:00"
                     })
            {
                Assert.That(serialized, Does.Not.Contain(sensitiveValue));
            }
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_MissingOrWrongSecret_ReturnsRejectedWithPayloadHash()
    {
        var adapter = CreateAdapter(out _, CreateIpnSettings());
        var body = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var expectedHash = Sha256Hex(body);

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
    public void AuthenticateAndNormalizeWebhook_EmptyBodyWithWrongSecret_ReturnsRejectedWithEmptyBytesHash()
    {
        var adapter = CreateAdapter(out _, CreateIpnSettings());

        var result = adapter.AuthenticateAndNormalizeWebhook(ReadOnlySpan<byte>.Empty, "wrong-secret");

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.False);
            Assert.That(result.IsMalformedPayload, Is.False);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.PayloadSha256, Is.EqualTo(EmptySha256));
        });
    }

    [TestCase("{not-json")]
    [TestCase("")]
    [TestCase("[]")]
    public void AuthenticateAndNormalizeWebhook_CorrectSecretWithMalformedBody_ReturnsMalformed(string rawBody)
    {
        var adapter = CreateAdapter(out _, CreateIpnSettings());
        var body = Encoding.UTF8.GetBytes(rawBody);

        var result = adapter.AuthenticateAndNormalizeWebhook(body, IpnSecretKey);

        Assert.Multiple(() =>
        {
            Assert.That(result.IsAuthenticated, Is.True);
            Assert.That(result.IsMalformedPayload, Is.True);
            Assert.That(result.NormalizedPayload, Is.Null);
            Assert.That(result.PayloadSha256, Is.EqualTo(Sha256Hex(body)));
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_EmptyConfiguredSecret_RejectsMatchingAndBlankHeaders()
    {
        var defaultSettingsAdapter = CreateAdapter(out _);
        var blankSecretAdapter = CreateAdapter(out _, new PaymentSettings { IpnSecretKey = "   " });
        var body = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var expectedHash = Sha256Hex(body);

        var results = new[]
        {
            defaultSettingsAdapter.AuthenticateAndNormalizeWebhook(body, string.Empty),
            defaultSettingsAdapter.AuthenticateAndNormalizeWebhook(body, "   "),
            defaultSettingsAdapter.AuthenticateAndNormalizeWebhook(body, "anything"),
            blankSecretAdapter.AuthenticateAndNormalizeWebhook(body, "   "),
            blankSecretAdapter.AuthenticateAndNormalizeWebhook(body, string.Empty)
        };

        Assert.Multiple(() =>
        {
            foreach (var result in results)
            {
                Assert.That(result.IsAuthenticated, Is.False);
                Assert.That(result.IsMalformedPayload, Is.False);
                Assert.That(result.NormalizedPayload, Is.Null);
                Assert.That(result.PayloadSha256, Is.EqualTo(expectedHash));
            }
        });
    }

    [Test]
    public void AuthenticateAndNormalizeWebhook_ReplayedAndTransactionVoidPayloads_DeriveStableDistinctNotificationIds()
    {
        var adapter = CreateAdapter(out _, CreateIpnSettings());
        var firstBody = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var replayBody = Encoding.UTF8.GetBytes(CreateValidIpnPayload().ToJsonString());
        var transactionVoidPayload = CreateValidIpnPayload();
        transactionVoidPayload["notification_type"] = "TRANSACTION_VOID";
        var transactionVoidBody = Encoding.UTF8.GetBytes(transactionVoidPayload.ToJsonString());

        var first = adapter.AuthenticateAndNormalizeWebhook(firstBody, IpnSecretKey);
        var replay = adapter.AuthenticateAndNormalizeWebhook(replayBody, IpnSecretKey);
        var transactionVoid = adapter.AuthenticateAndNormalizeWebhook(transactionVoidBody, IpnSecretKey);

        Assert.Multiple(() =>
        {
            Assert.That(first.NormalizedPayload!.NotificationId, Is.EqualTo(OrderPaidNotificationId));
            Assert.That(replay.NormalizedPayload!.NotificationId, Is.EqualTo(OrderPaidNotificationId));
            Assert.That(
                replay.NormalizedPayload.NotificationId,
                Is.EqualTo(first.NormalizedPayload.NotificationId));
            Assert.That(transactionVoid.IsAuthenticated, Is.True);
            Assert.That(transactionVoid.NormalizedPayload!.NotificationType, Is.EqualTo("TRANSACTION_VOID"));
            Assert.That(
                transactionVoid.NormalizedPayload.NotificationId,
                Is.EqualTo(TransactionVoidNotificationId));
            Assert.That(
                transactionVoid.NormalizedPayload.NotificationId,
                Is.Not.EqualTo(OrderPaidNotificationId));
        });
    }

    private static MockPaymentProviderAdapter CreateAdapter(
        out MockPaymentScenarioStore store,
        PaymentSettings? settings = null)
    {
        store = new MockPaymentScenarioStore();
        return new MockPaymentProviderAdapter(settings ?? new PaymentSettings(), store);
    }

    private static PaymentCheckoutFormBuildRequest CreateCheckoutRequest(Uri? returnUrl = null) => new(
        PaymentOrderId: PaymentOrderId,
        AttemptNumber: 1,
        ProviderOrderRef: ProviderOrderRef,
        AmountVnd: 2_000_000,
        Currency: PaymentCurrency.VND,
        ReturnUrl: returnUrl ?? new Uri(LocalReturnUrlString));

    private static PaymentSettings CreateIpnSettings() => new()
    {
        IpnSecretKey = IpnSecretKey
    };

    private static void AssertValidationFailed(TestDelegate action)
    {
        var exception = Assert.Throws<DomainValidationException>(action);
        Assert.That(exception!.ErrorCode, Is.EqualTo(ProblemCodes.ValidationFailed));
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
        ["customer"] = "customer-secret",
        ["order"] = new JsonObject
        {
            ["id"] = "SEPAY-ORDER-1",
            ["order_invoice_number"] = ProviderOrderRef,
            ["order_amount"] = "50000.00",
            ["order_currency"] = "VND",
            ["order_status"] = "CAPTURED",
            ["order_description"] = "private-order-description"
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

    private static string Sha256Hex(ReadOnlySpan<byte> bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class UnusedHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException(
                "Sepay adapter must not call HttpClient during webhook normalization.");
    }
}
