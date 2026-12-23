using RoomToRentRadar.Application.DTOs;
using RoomToRentRadar.Application.Exceptions;
using RoomToRentRadar.Application.Ports.Inbound;
using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Queries the Sandbox payment gateway server-to-server to reconcile an unconfirmed, pending,
/// timed-out, or potentially late-settled deposit transaction.
/// </summary>
public sealed class ReconcileDepositTransactionUseCase : IReconcileDepositTransactionUseCase
{
    private const int MaxConcurrencyRetries = 4;
    private static readonly TimeSpan NotFoundFailureGracePeriod = TimeSpan.FromMinutes(2);

    private readonly IDepositTransactionRepository _repository;
    private readonly IDepositPaymentGateway _paymentGateway;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _cancellationWindow;

    public ReconcileDepositTransactionUseCase(
        IDepositTransactionRepository repository,
        IDepositPaymentGateway paymentGateway,
        TimeProvider timeProvider,
        DepositCancellationReconciliationPolicy? cancellationPolicy = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _paymentGateway = paymentGateway ?? throw new ArgumentNullException(nameof(paymentGateway));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _cancellationWindow = (cancellationPolicy ?? DepositCancellationReconciliationPolicy.Default).Window;
    }

    public async Task<DepositTransactionDto> ExecuteAsync(
        ReconcileDepositTransactionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.TransactionId == Guid.Empty)
        {
            throw new DepositValidationException("invalid_transaction_id", "Transaction identifier is required.", "transactionId");
        }

        if (command.ActorUserId == Guid.Empty)
        {
            throw new DepositAccessDeniedException("Authenticated user identifier is required.");
        }

        var existing = await _repository.GetByIdAsync(command.TransactionId, cancellationToken);
        if (existing is null)
        {
            throw new DepositNotFoundException($"Deposit transaction '{command.TransactionId}' was not found.");
        }

        var authorized = command.ActorRole switch
        {
            UserRole.Admin => true,
            UserRole.Student => existing.StudentId == command.ActorUserId,
            _ => false
        };

        if (!authorized)
        {
            throw new DepositAccessDeniedException("You are not authorized to reconcile this deposit transaction.");
        }

        var updated = await ReconcileInternalAsync(existing, cancellationToken);
        return updated.ToDto();
    }

    internal async Task<DepositTransaction> ReconcileInternalAsync(
        DepositTransaction initial,
        CancellationToken cancellationToken)
    {
        var result = await ReconcileWithGatewayAsync(initial, forCancellation: false, cancellationToken);
        return result.Transaction;
    }

    internal Task<(DepositTransaction Transaction, bool CanCancel)> ReconcileForCancellationAsync(
        DepositTransaction initial, CancellationToken cancellationToken) =>
        ReconcileWithGatewayAsync(initial, forCancellation: true, cancellationToken);

    private async Task<(DepositTransaction Transaction, bool CanCancel)> ReconcileWithGatewayAsync(
        DepositTransaction initial, bool forCancellation, CancellationToken cancellationToken)
    {
        // Succeeded and RequiresManualReview are finalized and never move backward.
        if (initial.Status is DepositTransactionStatus.Succeeded or DepositTransactionStatus.RequiresManualReview)
        {
            return (initial, false);
        }

        if (!_paymentGateway.IsEnabled)
        {
            throw new DepositGatewayUnavailableException(
                "deposit_payment_disabled",
                "Deposit payment feature is currently disabled.",
                isTimeout: false,
                transactionId: initial.Id,
                transactionCode: initial.TransactionCode);
        }

        // Perform external provider query strictly outside any DB transaction/lock.
        if (!string.Equals(initial.Provider, _paymentGateway.ProviderName, StringComparison.OrdinalIgnoreCase))
            throw new DepositGatewayUnavailableException("deposit_provider_mismatch",
                "This transaction belongs to a different payment provider.");
        GatewayQueryTransactionResult queryResult;
        try
        {
            queryResult = await _paymentGateway.QueryTransactionAsync(
                new GatewayQueryTransactionRequest(
                    TransactionCode: initial.TransactionCode,
                    ProviderOrderId: initial.ProviderOrderId,
                    ExpectedAmountVnd: initial.DepositAmount.Amount,
                    ExpectedCurrency: initial.DepositAmount.Currency),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordUncertainAttemptAsync(initial, "gateway_query_timeout", "Payment gateway query failed or timed out.", cancellationToken);
            throw new DepositGatewayUnavailableException(
                "gateway_query_timeout",
                "Payment gateway status query failed or timed out. Transaction state has been preserved for retry.",
                isTimeout: true,
                transactionId: initial.Id,
                transactionCode: initial.TransactionCode,
                innerException: ex);
        }

        if (queryResult.State == GatewayTransactionState.UncertainOrTimeout ||
            (queryResult.State == GatewayTransactionState.Succeeded &&
             (string.IsNullOrWhiteSpace(queryResult.ProviderTransactionId) ||
              !queryResult.VerifiedAmount.HasValue ||
              queryResult.VerifiedAmount.Value <= 0m)))
        {
            var failureCode = queryResult.State == GatewayTransactionState.Succeeded
                ? "gateway_incomplete_success_response"
                : queryResult.FailureCode ?? "gateway_query_timeout";
            var failureMessage = queryResult.State == GatewayTransactionState.Succeeded
                ? "Payment gateway reported success without complete verifiable transaction details. Transaction state has been preserved for retry."
                : queryResult.ProviderResponseMessage ?? "Payment gateway status query was inconclusive.";

            await RecordUncertainAttemptAsync(
                initial,
                failureCode,
                failureMessage,
                cancellationToken);
            throw new DepositGatewayUnavailableException(
                failureCode,
                queryResult.State == GatewayTransactionState.Succeeded
                    ? failureMessage
                    : "Payment gateway status query timed out or returned an inconclusive result. Transaction state has been preserved for retry.",
                isTimeout: string.Equals(failureCode, "gateway_timeout", StringComparison.Ordinal),
                transactionId: initial.Id,
                transactionCode: initial.TransactionCode);
        }

        if (forCancellation && queryResult is { State: GatewayTransactionState.Pending, IsAwaitingUserConfirmation: true })
        {
            // Use the version read before the gateway call so a concurrent payment result fences the cancellation.
            return (initial, true);
        }

        var current = initial;
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            if (attempt > 0)
            {
                current = await _repository.GetByIdAsync(initial.Id, cancellationToken)
                    ?? throw new DepositNotFoundException($"Deposit transaction '{initial.Id}' was not found.");
            }

            if (current.Status is DepositTransactionStatus.Succeeded or DepositTransactionStatus.RequiresManualReview)
            {
                return (current, false);
            }

            var now = _timeProvider.GetUtcNow();
            ApplyReconciliationResult(current, queryResult, now);

            if (await _repository.TryUpdateTransactionAsync(current, cancellationToken))
            {
                return (current, false);
            }
        }

        throw new DepositConflictException(
            "reconcile_concurrency_conflict",
            "Concurrent updates prevented saving reconciliation results. Please retry.",
            retryAfterSeconds: 2);
    }

    internal async Task<DateTimeOffset?> RecordDeferredFailureAttemptAsync(
        DepositTransaction initial,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            // Always reload a clean persisted snapshot so a failed reconciliation attempt
            // can never accidentally persist partial in-memory mutations.
            var current = await _repository.GetByIdAsync(initial.Id, cancellationToken);
            var now = _timeProvider.GetUtcNow();
            if (current is null || !CanDefer(current, now))
            {
                return null;
            }

            var nextReconcileAt = Defer(current, now);

            if (await _repository.TryUpdateTransactionAsync(current, cancellationToken))
            {
                return nextReconcileAt;
            }
        }

        return null;
    }

    private async Task RecordUncertainAttemptAsync(
        DepositTransaction initial,
        string reasonCode,
        string reason,
        CancellationToken cancellationToken)
    {
        var current = initial;
        for (var attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            if (attempt > 0)
            {
                var reloaded = await _repository.GetByIdAsync(initial.Id, cancellationToken);
                if (reloaded is null)
                {
                    return;
                }

                current = reloaded;
            }

            var now = _timeProvider.GetUtcNow();
            if (!CanDefer(current, now))
            {
                return;
            }

            Defer(current, now);
            if (current.Status == DepositTransactionStatus.Initiating)
            {
                current.MarkUnknown(reasonCode, reason, null, null, now);
            }

            if (await _repository.TryUpdateTransactionAsync(current, cancellationToken))
            {
                return;
            }
        }
    }

    private bool CanDefer(DepositTransaction transaction, DateTimeOffset now) =>
        transaction.IsActiveInFlight ||
        (transaction.IsCancelledByStudent && transaction.GetCancellationReconcileDeadline(_cancellationWindow) > now);

    private DateTimeOffset Defer(DepositTransaction transaction, DateTimeOffset now)
    {
        var next = now.Add(DepositTransaction.ComputeReconciliationBackoff(transaction.ReconciliationAttempts + 1));
        if (transaction.IsCancelledByStudent)
        {
            return transaction.DeferCancellationReconciliation(now, next, _cancellationWindow);
        }

        transaction.RecordReconciliationDeferred(now, next);
        return next;
    }

    private void ApplyReconciliationResult(
        DepositTransaction transaction, GatewayQueryTransactionResult result, DateTimeOffset now)
    {
        if (transaction.IsCancelledByStudent && result.State != GatewayTransactionState.Succeeded)
        {
            if (result.State is GatewayTransactionState.Failed or GatewayTransactionState.Expired ||
                !CanDefer(transaction, now))
            {
                transaction.CompleteCancellationReconciliation(now);
            }
            else
            {
                Defer(transaction, now);
            }

            return;
        }

        ApplyQueryResult(transaction, result, now);
        transaction.RecordReconciliationAttempt(now);
    }

    private static void ApplyQueryResult(
        DepositTransaction transaction,
        GatewayQueryTransactionResult queryResult,
        DateTimeOffset utcNow)
    {
        switch (queryResult.State)
        {
            case GatewayTransactionState.Succeeded:
                if (!queryResult.VerifiedAmount.HasValue || queryResult.VerifiedAmount.Value <= 0m ||
                    string.IsNullOrWhiteSpace(queryResult.ProviderTransactionId))
                {
                    throw new DepositGatewayUnavailableException(
                        "gateway_incomplete_success_response",
                        $"Payment gateway query reported success without complete verifiable details for transaction '{transaction.TransactionCode}'.",
                        transactionId: transaction.Id,
                        transactionCode: transaction.TransactionCode);
                }

                transaction.ApplyVerifiedSuccess(
                    providerTransactionId: queryResult.ProviderTransactionId,
                    verifiedAmount: queryResult.VerifiedAmount.Value,
                    verifiedCurrency: queryResult.VerifiedCurrency ?? DepositTransaction.DefaultCurrency,
                    paidAtUtc: queryResult.PaidAtUtc ?? utcNow,
                    providerResponseCode: queryResult.ProviderResponseCode,
                    providerResponseMessage: queryResult.ProviderResponseMessage,
                    utcNow: utcNow);
                break;

            case GatewayTransactionState.Pending:
                if (transaction.Status is DepositTransactionStatus.Initiating or DepositTransactionStatus.Unknown)
                {
                    transaction.MarkPendingConfirmedByProvider(
                        queryResult.ProviderResponseCode,
                        queryResult.ProviderResponseMessage,
                        utcNow);
                }

                break;

            case GatewayTransactionState.Failed:
                transaction.ApplyVerifiedFailure(
                    failureCode: queryResult.FailureCode ?? "payment_failed",
                    failureReason: queryResult.ProviderResponseMessage ?? "Payment failed at gateway.",
                    providerResponseCode: queryResult.ProviderResponseCode,
                    providerResponseMessage: queryResult.ProviderResponseMessage,
                    utcNow: utcNow);
                break;

            case GatewayTransactionState.Expired:
                transaction.MarkExpired(
                    providerResponseCode: queryResult.ProviderResponseCode,
                    providerResponseMessage: queryResult.ProviderResponseMessage,
                    utcNow: utcNow);
                break;

            case GatewayTransactionState.NotFound:
                if (utcNow >= transaction.ExpiresAtUtc)
                {
                    transaction.MarkExpired(
                        providerResponseCode: queryResult.ProviderResponseCode,
                        providerResponseMessage: queryResult.ProviderResponseMessage,
                        utcNow: utcNow);
                }
                else if (transaction.Status is DepositTransactionStatus.Initiating or DepositTransactionStatus.Unknown &&
                         utcNow >= transaction.CreatedAtUtc.Add(NotFoundFailureGracePeriod))
                {
                    transaction.ApplyVerifiedFailure(
                        failureCode: "provider_order_not_found",
                        failureReason: "Payment gateway confirmed that no order exists for this deposit transaction.",
                        providerResponseCode: queryResult.ProviderResponseCode,
                        providerResponseMessage: queryResult.ProviderResponseMessage,
                        utcNow: utcNow);
                }

                break;
        }
    }
}
