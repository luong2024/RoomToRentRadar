using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Payments;

public sealed class ReconcilePendingPaymentsUseCase : IReconcilePendingPaymentsUseCase
{
    private static readonly TimeSpan ProviderOutageExpiryGrace = TimeSpan.FromMinutes(5);

    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly PaymentEvidenceNotifier _notifier;
    private readonly ILogger<ReconcilePendingPaymentsUseCase> _logger;

    public ReconcilePendingPaymentsUseCase(
        IPaymentProviderPort paymentProvider,
        IPaymentWebhookEventRepository paymentWebhookEventRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IRoomRepository roomRepository,
        IUnitOfWork unitOfWork,
        IClock clock,
        PaymentEvidenceNotifier notifier,
        ILogger<ReconcilePendingPaymentsUseCase> logger)
    {
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(paymentWebhookEventRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(notifier);
        ArgumentNullException.ThrowIfNull(logger);

        _paymentProvider = paymentProvider;
        _paymentWebhookEventRepository = paymentWebhookEventRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _roomRepository = roomRepository;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _notifier = notifier;
        _logger = logger;
    }

    public async Task<ReconcilePendingPaymentsResult> ExecuteAsync(
        ReconcilePendingPaymentsCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = _clock.UtcNow;
        var correlationId = string.IsNullOrWhiteSpace(command.CorrelationId)
            ? Guid.NewGuid().ToString("N")
            : command.CorrelationId.Trim();
        var orders = await _paymentOrderRepository
            .ListActiveAsync(
                maxCount: ReconcilePendingPaymentsCommand.MaxOrdersPerSweep + 1,
                after: command.After,
                provider: _paymentProvider.Provider,
                ct: ct)
            .ConfigureAwait(false);
        var processedCount = Math.Min(orders.Count, ReconcilePendingPaymentsCommand.MaxOrdersPerSweep);
        for (var index = 0; index < processedCount; index++)
        {
            ct.ThrowIfCancellationRequested();
            await ReconcileOrderAsync(orders[index], now, correlationId, ct).ConfigureAwait(false);
        }

        var lastProcessed = processedCount == 0
            ? null
            : new PaymentReconciliationCursor(
                orders[processedCount - 1].ExpiresAtUtc,
                orders[processedCount - 1].Id);
        return new ReconcilePendingPaymentsResult(
            processedCount,
            HasMore: orders.Count > processedCount,
            lastProcessed);
    }

    private async Task ReconcileOrderAsync(
        PaymentOrder order,
        DateTime now,
        string correlationId,
        CancellationToken ct)
    {
        var lookups = new List<ReconciliationLookup>();
        var providerUnavailable = false;
        foreach (var attempt in order.Attempts.OrderBy(item => item.AttemptNumber))
        {
            try
            {
                var lookup = await _paymentProvider
                    .LookupOrderAsync(attempt.ProviderOrderRef, ct)
                    .ConfigureAwait(false);
                lookups.Add(new ReconciliationLookup(attempt, lookup));
            }
            catch (PaymentProviderUnavailableException)
            {
                providerUnavailable = true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                providerUnavailable = true;
            }
        }

        var decision = SelectReconciliationDecision(lookups);
        if (decision.Decisive is null && !HasReachedExpiryThreshold(order, now, providerUnavailable))
        {
            LogOrderOutcome(
                order.Id,
                correlationId,
                new ReconciliationOrderOutcome(
                    providerUnavailable ? "ProviderUnavailable" : "Pending",
                    ReviewReason: null,
                    ProviderEventKey: null));
            return;
        }

        var pendingPushes = new List<PendingPush>();
        ReconciliationOrderOutcome? outcome = null;
        try
        {
            await _unitOfWork.ExecuteAsync(
                async innerCt =>
                {
                    outcome = await ApplyReconciliationAsync(order.Id, decision, now, pendingPushes, innerCt)
                        .ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
        }
        catch (PaymentConflictException exception)
        {
            LogOrderOutcome(
                order.Id,
                correlationId,
                new ReconciliationOrderOutcome(
                    "ConflictSkipped",
                    ReviewReason: null,
                    ProviderEventKey: null,
                    ExceptionType: exception.GetType().Name));
            return;
        }
        catch (ConcurrencyConflictException exception)
        {
            LogOrderOutcome(
                order.Id,
                correlationId,
                new ReconciliationOrderOutcome(
                    "ConcurrencyConflictSkipped",
                    ReviewReason: null,
                    ProviderEventKey: null,
                    ExceptionType: exception.GetType().Name));
            return;
        }

        LogOrderOutcome(
            order.Id,
            correlationId,
            outcome ?? new ReconciliationOrderOutcome("SkippedInactive", null, null));

        await _notifier.DispatchPendingPushesAsync(pendingPushes, ct).ConfigureAwait(false);
    }

    private void LogOrderOutcome(
        string paymentOrderId,
        string correlationId,
        ReconciliationOrderOutcome outcome)
    {
        var level = outcome.Outcome switch
        {
            "Applied" or "Expired" or "ExistingEvidence" => LogLevel.Information,
            "NeedsReview" or "ConflictSkipped" or "ConcurrencyConflictSkipped" => LogLevel.Warning,
            _ => LogLevel.Debug
        };
        _logger.Log(
            level,
            "Payment reconciliation order result: order {PaymentOrderId}, correlation {CorrelationId}, outcome {Outcome}, review reason {ReviewReason}, provider event key {ProviderEventKey}, exception type {ExceptionType}.",
            paymentOrderId,
            correlationId,
            outcome.Outcome,
            outcome.ReviewReason?.ToString(),
            outcome.ProviderEventKey,
            outcome.ExceptionType);
    }

    private static bool HasReachedExpiryThreshold(
        PaymentOrder order,
        DateTime now,
        bool providerUnavailable)
    {
        var threshold = providerUnavailable
            ? order.ExpiresAtUtc.Add(ProviderOutageExpiryGrace)
            : order.ExpiresAtUtc;
        return now >= threshold;
    }

    private static ReconciliationDecision SelectReconciliationDecision(
        IReadOnlyList<ReconciliationLookup> lookups)
    {
        var candidates = lookups
            .Select(lookup => (Lookup: lookup, Priority: GetDecisiveOutcomePriority(lookup)))
            .Where(candidate => candidate.Priority is not null)
            .OrderBy(candidate => candidate.Priority)
            .ThenBy(candidate => candidate.Lookup.Attempt.AttemptNumber)
            .ToList();
        if (candidates.Count == 0)
        {
            return new ReconciliationDecision(Decisive: null, ForcedReviewReason: null);
        }

        var decisive = candidates[0].Lookup;
        var capturedCount = candidates.Count(candidate =>
            candidate.Lookup.Lookup.Outcome == PaymentProviderLookupOutcome.Captured);
        return capturedCount > 1
            ? new ReconciliationDecision(decisive, PaymentReviewReasonCode.ContradictoryEvidence)
            : new ReconciliationDecision(decisive, ForcedReviewReason: null);
    }

    private static int? GetDecisiveOutcomePriority(ReconciliationLookup candidate)
    {
        var outcome = candidate.Lookup.Outcome;
        if (!LooksDecisive(outcome))
        {
            return null;
        }

        if (outcome == PaymentProviderLookupOutcome.TerminalAttemptFailed &&
            !PaymentEvidenceRules.IsOpenAttempt(candidate.Attempt.Status))
        {
            return null;
        }

        return outcome switch
        {
            PaymentProviderLookupOutcome.Captured => 1,
            PaymentProviderLookupOutcome.TerminalOrderFailed => 2,
            PaymentProviderLookupOutcome.Voided => 3,
            PaymentProviderLookupOutcome.Contradictory => 4,
            PaymentProviderLookupOutcome.TerminalAttemptFailed => 5,
            _ => null
        };
    }

    private static bool LooksDecisive(PaymentProviderLookupOutcome outcome) =>
        outcome is not (PaymentProviderLookupOutcome.Pending or PaymentProviderLookupOutcome.NotFoundAtProvider);

    private async Task<ReconciliationOrderOutcome> ApplyReconciliationAsync(
        string paymentOrderId,
        ReconciliationDecision decision,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var provider = _paymentProvider.Provider;
        var decisive = decision.Decisive;
        var eventKey = decisive is null ? null : BuildReconciliationEventKey(paymentOrderId, decisive);
        if (eventKey is not null)
        {
            var existing = await _paymentWebhookEventRepository
                .GetByProviderEventKeyAsync(provider, eventKey, ct)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                return new ReconciliationOrderOutcome("ExistingEvidence", null, eventKey);
            }
        }

        var order = await _paymentOrderRepository.GetByIdAsync(paymentOrderId, ct).ConfigureAwait(false);
        if (order is null || !PaymentEvidenceRules.IsActiveOrder(order.Status))
        {
            return new ReconciliationOrderOutcome("SkippedInactive", null, eventKey);
        }

        if (decisive is null)
        {
            if (now >= order.ExpiresAtUtc)
            {
                order.Expire(now);
                await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
                return new ReconciliationOrderOutcome("Expired", null, null);
            }

            return new ReconciliationOrderOutcome("NoChange", null, null);
        }

        var matchedAttempt = order.Attempts
            .FirstOrDefault(attempt => string.Equals(attempt.Id, decisive.Attempt.Id, StringComparison.Ordinal));
        if (decision.ForcedReviewReason is { } forcedReason)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, forcedReason, decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return new ReconciliationOrderOutcome("NeedsReview", forcedReason, eventKey);
        }

        var lookup = decisive.Lookup;
        switch (lookup.Outcome)
        {
            case PaymentProviderLookupOutcome.Captured:
                var captureReviewReason = await ApplyReconciledCaptureAsync(
                    order, matchedAttempt, lookup, decisive, now, pendingPushes, ct).ConfigureAwait(false);
                return captureReviewReason is null
                    ? new ReconciliationOrderOutcome("Applied", null, eventKey)
                    : new ReconciliationOrderOutcome("NeedsReview", captureReviewReason, eventKey);
            case PaymentProviderLookupOutcome.TerminalAttemptFailed:
                var attemptFailureRecorded = await ApplyReconciledAttemptFailureAsync(
                    order, matchedAttempt, lookup, decisive, now, ct).ConfigureAwait(false);
                return attemptFailureRecorded
                    ? new ReconciliationOrderOutcome("Applied", null, eventKey)
                    : new ReconciliationOrderOutcome("SkippedAttemptMissing", null, eventKey);
            case PaymentProviderLookupOutcome.TerminalOrderFailed:
                await ApplyReconciledOrderFailureAsync(
                    order, matchedAttempt, lookup, decisive, now, ct).ConfigureAwait(false);
                return new ReconciliationOrderOutcome("Applied", null, eventKey);
            case PaymentProviderLookupOutcome.Voided:
                await FlagReconciledForReviewAsync(
                    order, matchedAttempt, PaymentReviewReasonCode.TransactionVoid,
                    decisive, now, pendingPushes, ct).ConfigureAwait(false);
                return new ReconciliationOrderOutcome(
                    "NeedsReview", PaymentReviewReasonCode.TransactionVoid, eventKey);
            case PaymentProviderLookupOutcome.Contradictory:
            default:
                await FlagReconciledForReviewAsync(
                    order, matchedAttempt, PaymentReviewReasonCode.ContradictoryEvidence,
                    decisive, now, pendingPushes, ct).ConfigureAwait(false);
                return new ReconciliationOrderOutcome(
                    "NeedsReview", PaymentReviewReasonCode.ContradictoryEvidence, eventKey);
        }
    }

    private async Task<PaymentReviewReasonCode?> FindCaptureReviewReasonAsync(
        PaymentOrder order,
        PaymentAttempt matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        CancellationToken ct)
    {
        if (!PaymentEvidenceRules.IsVnd(lookup.ReportedCurrency))
        {
            return PaymentReviewReasonCode.CurrencyMismatch;
        }

        if (!PaymentEvidenceRules.TryParseVndAmount(lookup.ReportedAmountRaw, out var reportedAmount) ||
            reportedAmount != order.AmountVnd)
        {
            return PaymentReviewReasonCode.AmountMismatch;
        }

        var txRef = lookup.ProviderTransactionRef?.Trim() ?? string.Empty;
        if (txRef.Length == 0)
        {
            return PaymentReviewReasonCode.ContradictoryEvidence;
        }

        if (await HasConflictingTransactionReferenceAsync(order, matchedAttempt, txRef, ct)
            .ConfigureAwait(false))
        {
            return PaymentReviewReasonCode.UnmatchedReference;
        }

        return PaymentEvidenceRules.IsOpenAttempt(matchedAttempt.Status)
            ? null
            : PaymentReviewReasonCode.ContradictoryEvidence;
    }

    private async Task<bool> HasConflictingTransactionReferenceAsync(
        PaymentOrder order,
        PaymentAttempt matchedAttempt,
        string txRef,
        CancellationToken ct)
    {
        if (matchedAttempt.ProviderTransactionRef is not null &&
            !string.Equals(matchedAttempt.ProviderTransactionRef.Trim(), txRef, StringComparison.Ordinal))
        {
            return true;
        }

        var existingOrder = await _paymentOrderRepository
            .GetByProviderTransactionRefAsync(txRef, ct)
            .ConfigureAwait(false);
        if (existingOrder is null)
        {
            return false;
        }

        if (!string.Equals(existingOrder.Id, order.Id, StringComparison.Ordinal))
        {
            return true;
        }

        return existingOrder.Attempts.Any(attempt =>
            !string.Equals(attempt.Id, matchedAttempt.Id, StringComparison.Ordinal) &&
            attempt.ProviderTransactionRef is not null &&
            string.Equals(attempt.ProviderTransactionRef.Trim(), txRef, StringComparison.Ordinal));
    }

    private async Task<PaymentReviewReasonCode?> ApplyReconciledCaptureAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        ReconciliationLookup decisive,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        if (matchedAttempt is null)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, PaymentReviewReasonCode.ContradictoryEvidence,
                decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return PaymentReviewReasonCode.ContradictoryEvidence;
        }

        var reviewReason = await FindCaptureReviewReasonAsync(order, matchedAttempt, lookup, ct)
            .ConfigureAwait(false);
        if (reviewReason is not null)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, reviewReason.Value,
                decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return reviewReason;
        }

        var room = await _roomRepository.GetByIdAsync(order.RoomId, ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, PaymentReviewReasonCode.RoomUnavailable,
                decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return PaymentReviewReasonCode.RoomUnavailable;
        }

        var txRef = lookup.ProviderTransactionRef!.Trim();
        order.ApplyVerifiedSuccess(matchedAttempt.Id, txRef, lookup.ProviderInternalOrderId, now);
        room.MarkRented();
        await _roomRepository.UpdateAsync(room, ct).ConfigureAwait(false);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        await _notifier.AddSuccessNotificationsAsync(order, room, now, pendingPushes, ct).ConfigureAwait(false);
        await AppendReconciliationEventAsync(
            order.Id,
            matchedAttempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            decisive,
            now,
            ct).ConfigureAwait(false);
        return null;
    }

    private async Task FlagReconciledForReviewAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentReviewReasonCode reason,
        ReconciliationLookup decisive,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        order.FlagRequiresReview(reason, now);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        await _notifier.AddAdminReviewNotificationsAsync(order, reason, now, pendingPushes, ct).ConfigureAwait(false);
        await AppendReconciliationEventAsync(
            order.Id,
            matchedAttempt?.Id ?? decisive.Attempt.Id,
            PaymentWebhookProcessingStatus.NeedsReview,
            noteCode: reason.ToString(),
            decisive,
            now,
            ct).ConfigureAwait(false);
    }

    private async Task<bool> ApplyReconciledAttemptFailureAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        ReconciliationLookup decisive,
        DateTime now,
        CancellationToken ct)
    {
        if (matchedAttempt is null)
        {
            return false;
        }

        var versionBefore = order.Version;
        var statusBefore = order.Status;
        order.RecordAttemptTerminalFailure(matchedAttempt.Id, lookup.NormalizedFailureCode, now);
        if (order.Status != statusBefore || order.Version != versionBefore)
        {
            await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        }
        else
        {
            await _paymentOrderRepository.UpdateAttemptOnlyAsync(order.Id, matchedAttempt, ct).ConfigureAwait(false);
        }

        await AppendReconciliationEventAsync(
            order.Id,
            matchedAttempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            decisive,
            now,
            ct).ConfigureAwait(false);
        return true;
    }

    private async Task ApplyReconciledOrderFailureAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        ReconciliationLookup decisive,
        DateTime now,
        CancellationToken ct)
    {
        var openMatchedAttemptId = matchedAttempt is not null && PaymentEvidenceRules.IsOpenAttempt(matchedAttempt.Status)
            ? matchedAttempt.Id
            : null;
        order.RecordOrderTerminalFailure(openMatchedAttemptId, lookup.NormalizedFailureCode, now);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        await AppendReconciliationEventAsync(
            order.Id,
            matchedAttempt?.Id ?? decisive.Attempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            decisive,
            now,
            ct).ConfigureAwait(false);
    }

    private async Task AppendReconciliationEventAsync(
        string paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookProcessingStatus processingStatus,
        string? noteCode,
        ReconciliationLookup decisive,
        DateTime now,
        CancellationToken ct)
    {
        var lookup = decisive.Lookup;
        var webhookEvent = PaymentWebhookEvent.CreateAccepted(
            id: Guid.NewGuid().ToString("N"),
            provider: _paymentProvider.Provider,
            providerEventKey: BuildReconciliationEventKey(paymentOrderId, decisive),
            payloadSha256: ComputeReconciliationPayloadSha256(lookup),
            paymentOrderId: paymentOrderId,
            paymentAttemptId: paymentAttemptId,
            processingStatus: processingStatus,
            providerNotificationType: null,
            providerOrderInvoiceNumber: lookup.ProviderOrderRef,
            providerTransactionRef: lookup.ProviderTransactionRef,
            providerOrderStatus: lookup.ProviderOrderStatus,
            providerTransactionStatus: lookup.ProviderTransactionStatus,
            reportedAmountRaw: lookup.ReportedAmountRaw,
            reportedCurrency: lookup.ReportedCurrency,
            noteCode: noteCode,
            receivedAtUtc: now,
            processedAtUtc: now);

        var appended = await _paymentWebhookEventRepository
            .TryAppendAsync(webhookEvent, ct)
            .ConfigureAwait(false);
        if (!appended)
        {
            throw new ConcurrencyConflictException(
                $"Reconciliation evidence for payment order '{paymentOrderId}' was already accepted concurrently.");
        }
    }

    private static string BuildReconciliationEventKey(string paymentOrderId, ReconciliationLookup decisive)
    {
        var reference = decisive.Lookup.ProviderTransactionRef?.Trim();
        var suffix = string.IsNullOrEmpty(reference)
            ? decisive.Lookup.Outcome.ToString()
            : reference;
        return $"reconcile:{paymentOrderId}:{decisive.Attempt.Id}:{suffix}";
    }

    private static string ComputeReconciliationPayloadSha256(PaymentProviderOrderLookupResult lookup)
    {
        var canonical = string.Join(
            "\n",
            new[]
            {
                "reconcile",
                lookup.Outcome.ToString(),
                lookup.ProviderOrderRef ?? string.Empty,
                lookup.ProviderOrderStatus ?? string.Empty,
                lookup.ProviderTransactionStatus ?? string.Empty,
                lookup.ProviderInternalOrderId ?? string.Empty,
                lookup.ProviderTransactionRef ?? string.Empty,
                lookup.ReportedAmountRaw ?? string.Empty,
                lookup.ReportedCurrency ?? string.Empty,
                lookup.NormalizedFailureCode ?? string.Empty
            });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private readonly record struct ReconciliationOrderOutcome(
        string Outcome,
        PaymentReviewReasonCode? ReviewReason,
        string? ProviderEventKey,
        string? ExceptionType = null);
}
