using System.Collections.Concurrent;
using System.Globalization;
using RoomToRentRadar.Ports.Outbound.ExternalServices;

namespace RoomToRentRadar.Infrastructure.Adapters.Mocks;

public sealed record MockPaymentScenario(
    PaymentProviderLookupOutcome Outcome,
    string? ReportedAmountRaw = null,
    string? ReportedCurrency = null,
    string? ProviderTransactionRef = null,
    string? ProviderOrderStatus = null,
    string? ProviderTransactionStatus = null,
    string? ProviderInternalOrderId = null,
    string? NormalizedFailureCode = null);

public sealed class MockPaymentScenarioStore
{
    private const string DefaultCurrency = "VND";
    private const string CapturedOrderStatus = "CAPTURED";
    private const string ApprovedTransactionStatus = "APPROVED";
    private const string PendingOrderStatus = "AUTHENTICATION_NOT_NEEDED";
    private const string CancelledOrderStatus = "CANCELLED";
    private const string FailedOrderStatus = "FAILED";
    private const string VoidedStatus = "VOIDED";
    private const string OrderCancelledFailureCode = "ORDER_CANCELLED";
    private const string OrderFailedFailureCode = "ORDER_FAILED";
    private const string TransactionVoidFailureCode = "TRANSACTION_VOID";
    private const string MockTransactionRefPrefix = "MOCK-TX-";

    private readonly ConcurrentDictionary<string, MockPaymentScenario> _scenarios = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _unavailableReferences = new(StringComparer.Ordinal);

    public void SetScenario(string providerOrderRef, MockPaymentScenario scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        StoreScenario(NormalizeReference(providerOrderRef), scenario);
    }

    public void SetCaptured(string providerOrderRef, long amountVnd, string currency = DefaultCurrency)
    {
        var trimmedReference = NormalizeReference(providerOrderRef);
        if (amountVnd <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(amountVnd),
                amountVnd,
                "Captured amount must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            throw new ArgumentException("Currency is required.", nameof(currency));
        }

        var scenario = new MockPaymentScenario(
            PaymentProviderLookupOutcome.Captured,
            ReportedAmountRaw: amountVnd.ToString(CultureInfo.InvariantCulture),
            ReportedCurrency: currency.Trim(),
            ProviderTransactionRef: $"{MockTransactionRefPrefix}{trimmedReference}",
            ProviderOrderStatus: CapturedOrderStatus,
            ProviderTransactionStatus: ApprovedTransactionStatus);
        StoreScenario(trimmedReference, scenario);
    }

    public void SetOutcome(string providerOrderRef, PaymentProviderLookupOutcome outcome)
    {
        var trimmedReference = NormalizeReference(providerOrderRef);
        StoreScenario(trimmedReference, CreateOutcomeScenario(trimmedReference, outcome));
    }

    public void SetUnavailable(string providerOrderRef)
    {
        var trimmedReference = NormalizeReference(providerOrderRef);
        _scenarios.TryRemove(trimmedReference, out _);
        _unavailableReferences[trimmedReference] = true;
    }

    public void Clear()
    {
        _scenarios.Clear();
        _unavailableReferences.Clear();
    }

    internal bool IsUnavailable(string providerOrderRef) =>
        _unavailableReferences.ContainsKey(providerOrderRef.Trim());

    internal MockPaymentScenario? GetScenario(string providerOrderRef) =>
        _scenarios.TryGetValue(providerOrderRef.Trim(), out var scenario) ? scenario : null;

    private void StoreScenario(string trimmedReference, MockPaymentScenario scenario)
    {
        _scenarios[trimmedReference] = scenario;
        _unavailableReferences.TryRemove(trimmedReference, out _);
    }

    private static string NormalizeReference(string? providerOrderRef)
    {
        var trimmed = providerOrderRef?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Provider order reference is required.", nameof(providerOrderRef));
        }

        return trimmed;
    }

    private static MockPaymentScenario CreateOutcomeScenario(
        string trimmedReference,
        PaymentProviderLookupOutcome outcome) =>
        outcome switch
        {
            PaymentProviderLookupOutcome.NotFoundAtProvider =>
                new MockPaymentScenario(PaymentProviderLookupOutcome.NotFoundAtProvider),
            PaymentProviderLookupOutcome.Pending =>
                new MockPaymentScenario(
                    PaymentProviderLookupOutcome.Pending,
                    ProviderOrderStatus: PendingOrderStatus),
            PaymentProviderLookupOutcome.TerminalAttemptFailed =>
                new MockPaymentScenario(
                    PaymentProviderLookupOutcome.TerminalAttemptFailed,
                    ProviderOrderStatus: CancelledOrderStatus,
                    NormalizedFailureCode: OrderCancelledFailureCode),
            PaymentProviderLookupOutcome.TerminalOrderFailed =>
                new MockPaymentScenario(
                    PaymentProviderLookupOutcome.TerminalOrderFailed,
                    ProviderOrderStatus: FailedOrderStatus,
                    NormalizedFailureCode: OrderFailedFailureCode),
            PaymentProviderLookupOutcome.Voided =>
                new MockPaymentScenario(
                    PaymentProviderLookupOutcome.Voided,
                    ProviderOrderStatus: VoidedStatus,
                    ProviderTransactionStatus: VoidedStatus,
                    NormalizedFailureCode: TransactionVoidFailureCode),
            PaymentProviderLookupOutcome.Contradictory =>
                new MockPaymentScenario(
                    PaymentProviderLookupOutcome.Contradictory,
                    ProviderTransactionRef: $"{MockTransactionRefPrefix}{trimmedReference}",
                    ProviderOrderStatus: CapturedOrderStatus,
                    ProviderTransactionStatus: ApprovedTransactionStatus),
            PaymentProviderLookupOutcome.Captured => throw new ArgumentException(
                "Use SetCaptured or SetScenario to register a captured outcome with amount details.",
                nameof(outcome)),
            _ => throw new ArgumentException("Unsupported payment provider lookup outcome.", nameof(outcome))
        };
}
