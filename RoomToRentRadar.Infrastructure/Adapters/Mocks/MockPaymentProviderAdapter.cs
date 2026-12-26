using System.Globalization;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Infrastructure.Adapters.Payments;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

public sealed class MockPaymentProviderAdapter : IPaymentProviderPort
{
    private const string MockMerchantId = "MOCK";
    private const string PurchaseOperation = "PURCHASE";
    private const string OrderDescriptionPrefix = "RoomToRentRadar mock deposit";
    private const string PendingOrderStatus = "AUTHENTICATION_NOT_NEEDED";
    private const string OutageMessage = "The mock payment provider is configured to simulate an outage.";

    private static readonly MockPaymentScenario DefaultPendingScenario =
        new(PaymentProviderLookupOutcome.Pending, ProviderOrderStatus: PendingOrderStatus);

    private readonly PaymentSettings _settings;
    private readonly MockPaymentScenarioStore _scenarioStore;

    public MockPaymentProviderAdapter(PaymentSettings settings, MockPaymentScenarioStore scenarioStore)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(scenarioStore);

        _settings = settings;
        _scenarioStore = scenarioStore;
    }

    public PaymentProvider Provider => PaymentProvider.Mock;

    public PaymentSignedCheckoutForm BuildSignedCheckoutForm(PaymentCheckoutFormBuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateCheckoutRequest(request);

        var providerOrderRef = request.ProviderOrderRef.Trim();
        var returnUrl = request.ReturnUrl.AbsoluteUri;
        var fields = new Dictionary<string, string>
        {
            ["order_amount"] = request.AmountVnd.ToString(CultureInfo.InvariantCulture),
            ["merchant"] = MockMerchantId,
            ["currency"] = request.Currency.ToString(),
            ["operation"] = PurchaseOperation,
            ["order_description"] = $"{OrderDescriptionPrefix} {providerOrderRef}",
            ["order_invoice_number"] = providerOrderRef,
            ["success_url"] = returnUrl,
            ["error_url"] = returnUrl,
            ["cancel_url"] = returnUrl
        };

        return new PaymentSignedCheckoutForm(
            FormActionUrl: request.ReturnUrl,
            FormActionOrigin: request.ReturnUrl.GetLeftPart(UriPartial.Authority),
            FormFields: fields);
    }

    public PaymentWebhookAuthResult AuthenticateAndNormalizeWebhook(
        ReadOnlySpan<byte> rawBodyUtf8,
        string? secretKeyHeader) =>
        SepayIpnParser.AuthenticateAndNormalize(rawBodyUtf8, secretKeyHeader, _settings.IpnSecretKey);

    public Task<PaymentProviderOrderLookupResult> LookupOrderAsync(
        string providerOrderRef,
        CancellationToken ct = default)
    {
        var trimmedRef = providerOrderRef?.Trim() ?? string.Empty;
        if (trimmedRef.Length == 0)
        {
            throw new ArgumentException("Provider order reference is required.", nameof(providerOrderRef));
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<PaymentProviderOrderLookupResult>(ct);
        }

        if (_scenarioStore.IsUnavailable(trimmedRef))
        {
            return Task.FromException<PaymentProviderOrderLookupResult>(
                new PaymentProviderUnavailableException(OutageMessage));
        }

        var scenario = _scenarioStore.GetScenario(trimmedRef) ?? DefaultPendingScenario;
        return Task.FromResult(new PaymentProviderOrderLookupResult(
            Outcome: scenario.Outcome,
            ProviderOrderRef: trimmedRef,
            ProviderOrderStatus: scenario.ProviderOrderStatus,
            ProviderTransactionStatus: scenario.ProviderTransactionStatus,
            ProviderInternalOrderId: scenario.ProviderInternalOrderId,
            ProviderTransactionRef: scenario.ProviderTransactionRef,
            ReportedAmountRaw: scenario.ReportedAmountRaw,
            ReportedCurrency: scenario.ReportedCurrency,
            NormalizedFailureCode: scenario.NormalizedFailureCode));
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
            !IsHttpOrHttps(request.ReturnUrl))
        {
            throw InvalidCheckoutRequest("Return URL must be an absolute HTTP or HTTPS URL.");
        }
    }

    private static bool IsHttpOrHttps(Uri returnUrl) =>
        string.Equals(returnUrl.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(returnUrl.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static DomainValidationException InvalidCheckoutRequest(string message) =>
        new(message, ProblemCodes.ValidationFailed);
}
