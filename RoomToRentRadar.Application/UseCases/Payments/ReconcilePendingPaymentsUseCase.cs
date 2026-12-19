using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Inbound.UseCases.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.UseCases.Payments;

/// <summary>
/// Runs one recovery/expiry sweep over active payment orders (BR-PAY-13, UC-55 E5/E6; no HTTP route):
/// looks up provider order detail for every attempt outside any DB transaction, recovers verified
/// CAPTURED evidence, records verified failures, expires stale orders when the provider is healthy or
/// after the +5 minute outage grace, and never marks an order Failed from a provider outage.
/// </summary>
public sealed class ReconcilePendingPaymentsUseCase : IReconcilePendingPaymentsUseCase
{
    // BR-PAY-12/13: provider 5xx/timeout grants up to +5 minutes past ExpiresAtUtc before expiry.
    private static readonly TimeSpan ProviderOutageExpiryGrace = TimeSpan.FromMinutes(5);

    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly PaymentEvidenceNotifier _notifier;

    public ReconcilePendingPaymentsUseCase(
        IPaymentProviderPort paymentProvider,
        IPaymentWebhookEventRepository paymentWebhookEventRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IRoomRepository roomRepository,
        IUnitOfWork unitOfWork,
        IClock clock,
        PaymentEvidenceNotifier notifier)
    {
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(paymentWebhookEventRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(notifier);

        _paymentProvider = paymentProvider;
        _paymentWebhookEventRepository = paymentWebhookEventRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _roomRepository = roomRepository;
        _unitOfWork = unitOfWork;
        _clock = clock;
        _notifier = notifier;
    }

    public async Task ExecuteAsync(
        ReconcilePendingPaymentsCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = _clock.UtcNow;
        var orders = await _paymentOrderRepository
            .ListActiveAsync(maxCount: 100, ct)
            .ConfigureAwait(false);

        foreach (var order in orders)
        {
            ct.ThrowIfCancellationRequested();
            await ReconcileOrderAsync(order, now, ct).ConfigureAwait(false);
        }
    }

    private async Task ReconcileOrderAsync(PaymentOrder order, DateTime now, CancellationToken ct)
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
                // BR-PAY-08/12/13: timeout/5xx leaves this attempt unknown and grants expiry grace;
                // decisive evidence already collected from other attempts can still be applied.
                providerUnavailable = true;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // BR-PAY-08/12/13: a provider HTTP timeout surfaces as TaskCanceledException before
                // the adapter wraps it, and still counts as an outage for expiry grace.
                providerUnavailable = true;
            }
        }

        var decision = SelectReconciliationDecision(lookups);
        if (decision.Decisive is null && !HasReachedExpiryThreshold(order, now, providerUnavailable))
        {
            return;
        }

        var pendingPushes = new List<PendingPush>();
        try
        {
            await _unitOfWork.ExecuteAsync(
                async innerCt =>
                {
                    await ApplyReconciliationAsync(order.Id, decision, now, pendingPushes, innerCt)
                        .ConfigureAwait(false);
                },
                ct).ConfigureAwait(false);
        }
        catch (PaymentConflictException)
        {
            // State changed concurrently; the next sweep or IPN owns the new state.
            return;
        }
        catch (ConcurrencyConflictException)
        {
            // Version or event-key race lost to a concurrent writer; roll back and continue.
            return;
        }

        await _notifier.DispatchPendingPushesAsync(pendingPushes, ct).ConfigureAwait(false);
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
        // Every attempt is evaluated so a previously applied failure cannot hide a later capture
        // or keep a past-expiry order from expiring (BR-PAY-07/13).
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

        // A terminal failure already recorded on a closed attempt must not be applied again.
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

    private async Task ApplyReconciliationAsync(
        string paymentOrderId,
        ReconciliationDecision decision,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var provider = _paymentProvider.Provider;
        var decisive = decision.Decisive;
        if (decisive is not null)
        {
            var existing = await _paymentWebhookEventRepository
                .GetByProviderEventKeyAsync(
                    provider,
                    BuildReconciliationEventKey(paymentOrderId, decisive),
                    ct)
                .ConfigureAwait(false);
            if (existing is not null)
            {
                return;
            }
        }

        var order = await _paymentOrderRepository.GetByIdAsync(paymentOrderId, ct).ConfigureAwait(false);
        if (order is null || !PaymentEvidenceRules.IsActiveOrder(order.Status))
        {
            return;
        }

        if (decisive is null)
        {
            if (now >= order.ExpiresAtUtc)
            {
                order.Expire(now);
                await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
            }

            return;
        }

        var matchedAttempt = order.Attempts
            .FirstOrDefault(attempt => string.Equals(attempt.Id, decisive.Attempt.Id, StringComparison.Ordinal));
        if (decision.ForcedReviewReason is { } forcedReason)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, forcedReason, decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return;
        }

        var lookup = decisive.Lookup;
        switch (lookup.Outcome)
        {
            case PaymentProviderLookupOutcome.Captured:
                await ApplyReconciledCaptureAsync(
                    order, matchedAttempt, lookup, decisive, now, pendingPushes, ct).ConfigureAwait(false);
                break;
            case PaymentProviderLookupOutcome.TerminalAttemptFailed:
                await ApplyReconciledAttemptFailureAsync(
                    order, matchedAttempt, lookup, decisive, now, ct).ConfigureAwait(false);
                break;
            case PaymentProviderLookupOutcome.TerminalOrderFailed:
                await ApplyReconciledOrderFailureAsync(
                    order, matchedAttempt, lookup, decisive, now, ct).ConfigureAwait(false);
                break;
            case PaymentProviderLookupOutcome.Voided:
                await FlagReconciledForReviewAsync(
                    order, matchedAttempt, PaymentReviewReasonCode.TransactionVoid,
                    decisive, now, pendingPushes, ct).ConfigureAwait(false);
                break;
            case PaymentProviderLookupOutcome.Contradictory:
            default:
                await FlagReconciledForReviewAsync(
                    order, matchedAttempt, PaymentReviewReasonCode.ContradictoryEvidence,
                    decisive, now, pendingPushes, ct).ConfigureAwait(false);
                break;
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

    private async Task ApplyReconciledCaptureAsync(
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
            return;
        }

        var reviewReason = await FindCaptureReviewReasonAsync(order, matchedAttempt, lookup, ct)
            .ConfigureAwait(false);
        if (reviewReason is not null)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, reviewReason.Value,
                decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return;
        }

        var room = await _roomRepository.GetByIdAsync(order.RoomId, ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available)
        {
            await FlagReconciledForReviewAsync(
                order, matchedAttempt, PaymentReviewReasonCode.RoomUnavailable,
                decisive, now, pendingPushes, ct).ConfigureAwait(false);
            return;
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

    private async Task ApplyReconciledAttemptFailureAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        ReconciliationLookup decisive,
        DateTime now,
        CancellationToken ct)
    {
        if (matchedAttempt is null)
        {
            return;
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
    }

    private async Task ApplyReconciledOrderFailureAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentProviderOrderLookupResult lookup,
        ReconciliationLookup decisive,
        DateTime now,
        CancellationToken ct)
    {
        // A terminal order failure still fails the order when the matched attempt is already closed.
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
}
