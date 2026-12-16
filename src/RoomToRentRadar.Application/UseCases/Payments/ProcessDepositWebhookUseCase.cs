using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Verifies and processes inbound Sandbox payment gateway webhooks/IPN notifications
/// with cryptographic signature checks, snapshot amount/currency matching, atomic deduplication,
/// and out-of-order / late-payment protection.
/// </summary>
public sealed class ProcessDepositWebhookUseCase : IProcessDepositWebhookUseCase
{
    private const int MaxConcurrencyRetries = 4;

    private readonly IDepositTransactionRepository _repository;
    private readonly IDepositPaymentGateway _paymentGateway;
    private readonly TimeProvider _timeProvider;

    public ProcessDepositWebhookUseCase(
        IDepositTransactionRepository repository,
        IDepositPaymentGateway paymentGateway,
        TimeProvider timeProvider)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _paymentGateway = paymentGateway ?? throw new ArgumentNullException(nameof(paymentGateway));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<ProcessDepositWebhookResult> ExecuteAsync(
        ProcessDepositWebhookCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (string.IsNullOrWhiteSpace(command.Provider) ||
            !string.Equals(command.Provider.Trim(), _paymentGateway.ProviderName, StringComparison.OrdinalIgnoreCase))
        {
            throw new DepositWebhookVerificationException(
                400,
                "unsupported_webhook_provider",
                $"Webhook provider '{command.Provider}' does not match configured sandbox gateway '{_paymentGateway.ProviderName}'.");
        }

        var verification = _paymentGateway.VerifyAndParseWebhook(
            new GatewayWebhookPayload(command.RawBody, command.Headers));

        if (!verification.IsSignatureValid)
        {
            throw new DepositWebhookVerificationException(
                401,
                verification.RejectionCode ?? "invalid_webhook_signature",
                verification.RejectionReason ?? "Webhook signature verification failed.");
        }

        if (!verification.IsPayloadValid || verification.Event is null)
        {
            throw new DepositWebhookVerificationException(
                400,
                verification.RejectionCode ?? "invalid_webhook_payload",
                verification.RejectionReason ?? "Webhook payload is malformed or missing required fields.");
        }

        var verifiedEvent = verification.Event;
        var initialTransaction = await _repository.GetByTransactionCodeAsync(verifiedEvent.TransactionCode, cancellationToken);
        if (initialTransaction is null)
        {
            throw new DepositWebhookVerificationException(
                404,
                "unknown_transaction_reference",
                $"No deposit transaction matched reference '{verifiedEvent.TransactionCode}'.");
        }

        ValidateEventAgainstSnapshot(initialTransaction, verifiedEvent);

        var current = initialTransaction;
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            if (attempt > 0)
            {
                current = await _repository.GetByIdAsync(initialTransaction.Id, cancellationToken)
                    ?? throw new DepositWebhookVerificationException(
                        404,
                        "unknown_transaction_reference",
                        $"Deposit transaction '{initialTransaction.TransactionCode}' is no longer available.");
                ValidateEventAgainstSnapshot(current, verifiedEvent);
            }

            if (await _repository.HasProcessedWebhookEventAsync(
                    current.RoomId,
                    verifiedEvent.Provider,
                    verifiedEvent.EventKey,
                    cancellationToken))
            {
                return new ProcessDepositWebhookResult(
                    Accepted: true,
                    WasDuplicate: true,
                    StateChanged: false,
                    OutcomeCode: "duplicate_webhook",
                    Transaction: current.ToDto());
            }

            var now = _timeProvider.GetUtcNow();
            var (stateChanged, outcomeCode) = ApplyWebhookTransition(current, verifiedEvent, now);

            var webhookRecord = new DepositWebhookRecord(
                EventKey: verifiedEvent.EventKey,
                Provider: verifiedEvent.Provider,
                ProviderTransactionId: verifiedEvent.ProviderTransactionId,
                ProviderResponseCode: verifiedEvent.ProviderResponseCode,
                ProcessedAtUtc: now);

            var applyResult = await _repository.TryApplyWebhookAndUpdateAsync(current, webhookRecord, cancellationToken);
            switch (applyResult.Outcome)
            {
                case DepositWebhookApplyOutcome.Applied:
                    return new ProcessDepositWebhookResult(
                        Accepted: true,
                        WasDuplicate: false,
                        StateChanged: stateChanged,
                        OutcomeCode: outcomeCode,
                        Transaction: (applyResult.Transaction ?? current).ToDto());

                case DepositWebhookApplyOutcome.DuplicateEvent:
                    return new ProcessDepositWebhookResult(
                        Accepted: true,
                        WasDuplicate: true,
                        StateChanged: false,
                        OutcomeCode: "duplicate_webhook",
                        Transaction: (applyResult.Transaction ?? current).ToDto());

                case DepositWebhookApplyOutcome.ConcurrencyConflict:
                    continue;
            }
        }

        throw new DepositConflictException(
            "webhook_concurrency_conflict",
            "Concurrent updates prevented applying the webhook notification; please retry.",
            retryAfterSeconds: 2);
    }

    private static void ValidateEventAgainstSnapshot(DepositTransaction transaction, GatewayVerifiedWebhookEvent verifiedEvent)
    {
        if (!string.Equals(transaction.ProviderOrderId, verifiedEvent.ProviderOrderId, StringComparison.Ordinal))
        {
            throw new DepositWebhookVerificationException(
                400,
                "provider_order_mismatch",
                "Webhook provider order reference does not match the stored deposit transaction.");
        }

        if (verifiedEvent.Amount != transaction.DepositAmount.Amount)
        {
            throw new DepositWebhookVerificationException(
                400,
                "amount_mismatch",
                "Webhook payment amount does not match the stored deposit snapshot amount.");
        }

        if (!string.Equals(verifiedEvent.Currency, transaction.DepositAmount.Currency, StringComparison.OrdinalIgnoreCase))
        {
            throw new DepositWebhookVerificationException(
                400,
                "currency_mismatch",
                "Webhook currency does not match the stored deposit snapshot currency.");
        }

        if (verifiedEvent.State == GatewayTransactionState.Succeeded &&
            string.IsNullOrWhiteSpace(verifiedEvent.ProviderTransactionId))
        {
            throw new DepositWebhookVerificationException(
                400,
                "invalid_provider_transaction_id",
                "Webhook success notification requires a valid non-empty provider transaction identifier.");
        }
    }

    private static (bool StateChanged, string OutcomeCode) ApplyWebhookTransition(
        DepositTransaction transaction,
        GatewayVerifiedWebhookEvent verifiedEvent,
        DateTimeOffset utcNow)
    {
        switch (verifiedEvent.State)
        {
            case GatewayTransactionState.Succeeded:
            {
                if (string.IsNullOrWhiteSpace(verifiedEvent.ProviderTransactionId))
                {
                    throw new DepositWebhookVerificationException(
                        400,
                        "invalid_provider_transaction_id",
                        "Webhook success notification requires a valid non-empty provider transaction identifier.");
                }

                var outcome = transaction.ApplyVerifiedSuccess(
                    providerTransactionId: verifiedEvent.ProviderTransactionId,
                    verifiedAmount: verifiedEvent.Amount,
                    verifiedCurrency: verifiedEvent.Currency,
                    paidAtUtc: verifiedEvent.EventTimeUtc,
                    providerResponseCode: verifiedEvent.ProviderResponseCode,
                    providerResponseMessage: verifiedEvent.ProviderResponseMessage,
                    utcNow: utcNow);

                return outcome switch
                {
                    DepositSuccessTransitionOutcome.TransitionedToSucceeded => (true, "succeeded"),
                    DepositSuccessTransitionOutcome.FlaggedLateSuccessForManualReview => (true, "late_success_manual_review"),
                    _ => (false, "already_succeeded")
                };
            }

            case GatewayTransactionState.Failed:
            {
                var outcome = transaction.ApplyVerifiedFailure(
                    failureCode: verifiedEvent.FailureCode ?? "payment_failed",
                    failureReason: verifiedEvent.ProviderResponseMessage ?? "Payment failed at gateway.",
                    providerResponseCode: verifiedEvent.ProviderResponseCode,
                    providerResponseMessage: verifiedEvent.ProviderResponseMessage,
                    utcNow: utcNow);

                return outcome switch
                {
                    DepositFailureTransitionOutcome.TransitionedToFailed => (true, "failed"),
                    DepositFailureTransitionOutcome.IgnoredBecauseAlreadySucceeded => (false, "ignored_already_succeeded"),
                    _ => (false, "already_terminal")
                };
            }

            case GatewayTransactionState.Expired:
            {
                var outcome = transaction.MarkExpired(
                    providerResponseCode: verifiedEvent.ProviderResponseCode,
                    providerResponseMessage: verifiedEvent.ProviderResponseMessage,
                    utcNow: utcNow);

                return outcome switch
                {
                    DepositExpirationTransitionOutcome.TransitionedToExpired => (true, "expired"),
                    DepositExpirationTransitionOutcome.IgnoredBecauseAlreadySucceeded => (false, "ignored_already_succeeded"),
                    _ => (false, "already_terminal")
                };
            }

            case GatewayTransactionState.Pending:
            {
                if (transaction.Status is DepositTransactionStatus.Initiating or DepositTransactionStatus.Unknown)
                {
                    transaction.MarkPendingConfirmedByProvider(
                        verifiedEvent.ProviderResponseCode,
                        verifiedEvent.ProviderResponseMessage,
                        utcNow);
                    return (true, "pending");
                }

                return (false, "pending_no_change");
            }

            default:
                return (false, "uncertain_ignored");
        }
    }
}
