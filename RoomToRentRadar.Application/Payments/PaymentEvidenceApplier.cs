using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Contracts.Common;
using RoomToRentRadar.Ports.Contracts.Requests.Payments;
using RoomToRentRadar.Ports.Contracts.Responses.Payments;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;
using RoomToRentRadar.Ports.Outbound.Transactions;

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// Applies authenticated SePay IPN evidence atomically (UC-55, BR-PAY-09..11, ADR-016 §7-8):
/// verifies auth before any parsing/normalization, dedupes accepted events, correlates known orders,
/// applies verified success (order + attempt + room + bilingual notifications) or flags evidence for
/// Admin review, and dispatches push notifications only after the transaction commits.
/// </summary>
public sealed class PaymentEvidenceApplier
{
    private const string OrderPaidNotificationType = "ORDER_PAID";
    private const string TransactionVoidNotificationType = "TRANSACTION_VOID";
    private const string ExpectedCurrency = "VND";
    private const string CapturedOrderStatus = "CAPTURED";
    private const string ApprovedTransactionStatus = "APPROVED";
    private const string DefaultLanguage = "en";
    private const string UnmatchedReferenceNote = "UnmatchedReference";
    // BR-PAY-12/13: provider 5xx/timeout grants up to +5 minutes past ExpiresAtUtc before expiry.
    private static readonly TimeSpan ProviderOutageExpiryGrace = TimeSpan.FromMinutes(5);

    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPaymentAdminRecipientRepository _paymentAdminRecipientRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRegistrationRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public PaymentEvidenceApplier(
        IPaymentProviderPort paymentProvider,
        IPaymentWebhookEventRepository paymentWebhookEventRepository,
        IPaymentOrderRepository paymentOrderRepository,
        IRoomRepository roomRepository,
        IUserRepository userRepository,
        IPaymentAdminRecipientRepository paymentAdminRecipientRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRegistrationRepository,
        IPushNotificationPort pushPort,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(paymentProvider);
        ArgumentNullException.ThrowIfNull(paymentWebhookEventRepository);
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(paymentAdminRecipientRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRegistrationRepository);
        ArgumentNullException.ThrowIfNull(pushPort);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _paymentProvider = paymentProvider;
        _paymentWebhookEventRepository = paymentWebhookEventRepository;
        _paymentOrderRepository = paymentOrderRepository;
        _roomRepository = roomRepository;
        _userRepository = userRepository;
        _paymentAdminRecipientRepository = paymentAdminRecipientRepository;
        _notificationRepository = notificationRepository;
        _deviceRegistrationRepository = deviceRegistrationRepository;
        _pushPort = pushPort;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<SepayIpnAckDto> ProcessWebhookAsync(
        ProcessSepayWebhookCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var auth = _paymentProvider.AuthenticateAndNormalizeWebhook(
            command.RawBodyUtf8.Span,
            command.SecretKeyHeader);
        var now = _clock.UtcNow;

        if (!auth.IsAuthenticated)
        {
            await AppendRejectedAuthAsync(auth.PayloadSha256, now, ct).ConfigureAwait(false);
            throw new InvalidTokenException("Payment webhook authentication failed.");
        }

        if (auth.IsMalformedPayload || auth.NormalizedPayload is null)
        {
            throw new DomainValidationException(
                "Malformed payment webhook payload.",
                ProblemCodes.ValidationFailed);
        }

        var payload = auth.NormalizedPayload;
        var (notificationType, eventKey) = ValidateNormalizedPayload(payload);
        var evidence = new WebhookEvidence(
            payload,
            notificationType,
            eventKey,
            auth.PayloadSha256,
            now);

        SepayIpnAckDto? acknowledgement = null;
        var pendingPushes = new List<PendingPush>();

        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                acknowledgement = await ProcessInTransactionAsync(
                    evidence,
                    pendingPushes,
                    innerCt).ConfigureAwait(false);
            },
            ct).ConfigureAwait(false);

        await DispatchPendingPushesAsync(pendingPushes, ct).ConfigureAwait(false);

        return acknowledgement
            ?? throw new InvalidOperationException(
                "Payment webhook processing finished without a result.");
    }

    /// <summary>
    /// Runs one recovery/expiry sweep over active payment orders (BR-PAY-13, UC-55 E5/E6):
    /// looks up provider order detail for every attempt outside any DB transaction, recovers
    /// verified CAPTURED evidence, records verified failures, expires stale orders when the
    /// provider is healthy or after the +5 minute outage grace, and never marks an order Failed
    /// from a provider outage.
    /// </summary>
    public async Task ReconcileAsync(CancellationToken ct = default)
    {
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
                return;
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

        await DispatchPendingPushesAsync(pendingPushes, ct).ConfigureAwait(false);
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
            !IsOpenAttempt(candidate.Attempt.Status))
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

    private async Task<SepayIpnAckDto> ProcessInTransactionAsync(
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var provider = _paymentProvider.Provider;
        var existing = await _paymentWebhookEventRepository
            .GetByProviderEventKeyAsync(provider, evidence.EventKey, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return new SepayIpnAckDto(
                true,
                PaymentWebhookProcessingStatus.DuplicateIgnored,
                existing.PaymentOrderId);
        }

        var payload = evidence.Payload;
        var invoiceRef = payload.Order.OrderInvoiceNumber?.Trim() ?? string.Empty;
        var txRef = payload.Transaction.TransactionId?.Trim() ?? string.Empty;
        var orderByInvoice = invoiceRef.Length == 0
            ? null
            : await _paymentOrderRepository
                .GetByProviderOrderRefAsync(invoiceRef, ct)
                .ConfigureAwait(false);
        var orderByTransaction = txRef.Length == 0
            ? null
            : await _paymentOrderRepository
                .GetByProviderTransactionRefAsync(txRef, ct)
                .ConfigureAwait(false);

        if (orderByInvoice is null && orderByTransaction is null)
        {
            await AppendAcceptedEventAsync(
                paymentOrderId: null,
                paymentAttemptId: null,
                PaymentWebhookProcessingStatus.UnmatchedOrder,
                UnmatchedReferenceNote,
                evidence,
                ct).ConfigureAwait(false);
            return new SepayIpnAckDto(
                true,
                PaymentWebhookProcessingStatus.UnmatchedOrder,
                null);
        }

        var order = orderByInvoice ?? orderByTransaction!;
        var matchedAttempt = order.Attempts.FirstOrDefault(attempt =>
            string.Equals(attempt.ProviderOrderRef, invoiceRef, StringComparison.Ordinal));
        var hasConflict = HasReferenceConflict(
            order,
            matchedAttempt,
            orderByInvoice,
            orderByTransaction,
            txRef);

        if (order.Status is PaymentOrderStatus.RequiresReview or PaymentOrderStatus.ResolvedOffline)
        {
            await AppendAcceptedEventAsync(
                order.Id,
                matchedAttempt?.Id,
                PaymentWebhookProcessingStatus.NeedsReview,
                order.ReviewReasonCode?.ToString(),
                evidence,
                ct).ConfigureAwait(false);
            return new SepayIpnAckDto(
                true,
                PaymentWebhookProcessingStatus.NeedsReview,
                order.Id);
        }

        if (string.Equals(
                evidence.NotificationType,
                TransactionVoidNotificationType,
                StringComparison.Ordinal))
        {
            // Succeeded only accepts TransactionVoid as its review reason (ADR-016); conflicting
            // references are still void evidence rather than an unsupported review reason.
            var reason = order.Status == PaymentOrderStatus.Succeeded || !hasConflict
                ? PaymentReviewReasonCode.TransactionVoid
                : PaymentReviewReasonCode.UnmatchedReference;
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                reason,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (order.Status == PaymentOrderStatus.Succeeded)
        {
            var conflictReason = EvaluateSucceededOrderPaidEvidenceReason(
                order,
                matchedAttempt,
                hasConflict,
                payload,
                txRef);
            if (conflictReason is not null)
            {
                return await RecordSucceededOrderEvidenceConflictAsync(
                    order,
                    matchedAttempt,
                    conflictReason.Value,
                    evidence,
                    pendingPushes,
                    ct).ConfigureAwait(false);
            }

            await AppendAcceptedEventAsync(
                order.Id,
                matchedAttempt?.Id,
                PaymentWebhookProcessingStatus.DuplicateIgnored,
                noteCode: null,
                evidence,
                ct).ConfigureAwait(false);
            return new SepayIpnAckDto(
                true,
                PaymentWebhookProcessingStatus.DuplicateIgnored,
                order.Id);
        }

        var evidenceReviewReason = EvaluateOrderPaidEvidenceReason(
            order,
            matchedAttempt,
            hasConflict,
            payload,
            txRef);
        if (evidenceReviewReason is not null)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                evidenceReviewReason.Value,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (order.Status is PaymentOrderStatus.Expired
            or PaymentOrderStatus.Cancelled
            or PaymentOrderStatus.Failed)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.LatePayment,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        return await ProcessActiveOrderPaidAsync(
            order,
            matchedAttempt!,
            txRef,
            evidence,
            pendingPushes,
            ct).ConfigureAwait(false);
    }

    private static PaymentReviewReasonCode? EvaluateOrderPaidEvidenceReason(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        bool hasConflict,
        SepayIpnRequest payload,
        string txRef)
    {
        if (hasConflict || matchedAttempt is null)
        {
            return PaymentReviewReasonCode.UnmatchedReference;
        }

        if (!IsVnd(payload.Order.OrderCurrency) || !IsVnd(payload.Transaction.TransactionCurrency))
        {
            return PaymentReviewReasonCode.CurrencyMismatch;
        }

        if (!MatchesOrderAmount(payload, order.AmountVnd))
        {
            return PaymentReviewReasonCode.AmountMismatch;
        }

        if (!IsCapturedApprovedOrderPaid(payload) || txRef.Length == 0)
        {
            return PaymentReviewReasonCode.ContradictoryEvidence;
        }

        // Attempts of an already-terminal order are expected to be closed (late evidence);
        // an active order must not treat a Failed/Expired attempt as a fresh success.
        if (IsActiveOrder(order.Status) && !IsOpenAttempt(matchedAttempt.Status))
        {
            return PaymentReviewReasonCode.ContradictoryEvidence;
        }

        return null;
    }

    private static PaymentReviewReasonCode? EvaluateSucceededOrderPaidEvidenceReason(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        bool hasConflict,
        SepayIpnRequest payload,
        string txRef)
    {
        if (hasConflict || matchedAttempt is null)
        {
            return PaymentReviewReasonCode.UnmatchedReference;
        }

        var recordedTxRef = matchedAttempt.ProviderTransactionRef?.Trim();
        if (string.IsNullOrEmpty(recordedTxRef) ||
            !string.Equals(recordedTxRef, txRef, StringComparison.Ordinal))
        {
            return PaymentReviewReasonCode.UnmatchedReference;
        }

        if (matchedAttempt.Status != PaymentAttemptStatus.Succeeded ||
            !IsVnd(payload.Order.OrderCurrency) ||
            !IsVnd(payload.Transaction.TransactionCurrency) ||
            !MatchesOrderAmount(payload, order.AmountVnd) ||
            !IsCapturedApprovedOrderPaid(payload) ||
            txRef.Length == 0)
        {
            return PaymentReviewReasonCode.ContradictoryEvidence;
        }

        return null;
    }

    private static bool IsCapturedApprovedOrderPaid(SepayIpnRequest payload) =>
        string.Equals(
            payload.Order.OrderStatus?.Trim(),
            CapturedOrderStatus,
            StringComparison.OrdinalIgnoreCase) &&
        string.Equals(
            payload.Transaction.TransactionStatus?.Trim(),
            ApprovedTransactionStatus,
            StringComparison.OrdinalIgnoreCase);

    private static bool MatchesOrderAmount(SepayIpnRequest payload, long orderAmount) =>
        TryParseVndAmount(payload.Order.OrderAmount, out var reportedOrderAmount) &&
        TryParseVndAmount(payload.Transaction.TransactionAmount, out var reportedTransactionAmount) &&
        reportedOrderAmount == orderAmount &&
        reportedTransactionAmount == orderAmount;

    private async Task<SepayIpnAckDto> RecordSucceededOrderEvidenceConflictAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentReviewReasonCode reason,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        // Succeeded is terminal per ADR-016: retain conflicting evidence and alert Admins without
        // rewriting the order status.
        await AppendAcceptedEventAsync(
            order.Id,
            matchedAttempt?.Id,
            PaymentWebhookProcessingStatus.NeedsReview,
            reason.ToString(),
            evidence,
            ct).ConfigureAwait(false);
        await AddAdminReviewNotificationsAsync(
            order,
            reason,
            evidence.Now,
            pendingPushes,
            ct).ConfigureAwait(false);

        return new SepayIpnAckDto(
            true,
            PaymentWebhookProcessingStatus.NeedsReview,
            order.Id);
    }

    private async Task<SepayIpnAckDto> ProcessActiveOrderPaidAsync(
        PaymentOrder order,
        PaymentAttempt matchedAttempt,
        string txRef,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var room = await _roomRepository.GetByIdAsync(order.RoomId, ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.RoomUnavailable,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        await ApplyVerifiedSuccessAsync(
            order,
            matchedAttempt,
            room,
            txRef,
            evidence,
            pendingPushes,
            ct).ConfigureAwait(false);
        return new SepayIpnAckDto(true, PaymentWebhookProcessingStatus.Applied, order.Id);
    }

    private async Task<SepayIpnAckDto> FlagForReviewAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        PaymentReviewReasonCode reason,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        order.FlagRequiresReview(reason, evidence.Now);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);
        await AppendAcceptedEventAsync(
            order.Id,
            matchedAttempt?.Id,
            PaymentWebhookProcessingStatus.NeedsReview,
            reason.ToString(),
            evidence,
            ct).ConfigureAwait(false);
        await AddAdminReviewNotificationsAsync(
            order,
            reason,
            evidence.Now,
            pendingPushes,
            ct).ConfigureAwait(false);

        return new SepayIpnAckDto(
            true,
            PaymentWebhookProcessingStatus.NeedsReview,
            order.Id);
    }

    private async Task ApplyVerifiedSuccessAsync(
        PaymentOrder order,
        PaymentAttempt matchedAttempt,
        Room room,
        string txRef,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var now = evidence.Now;
        order.ApplyVerifiedSuccess(matchedAttempt.Id, txRef, providerInternalOrderId: null, now);
        room.MarkRented();
        await _roomRepository.UpdateAsync(room, ct).ConfigureAwait(false);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);

        await AddSuccessNotificationsAsync(order, room, now, pendingPushes, ct).ConfigureAwait(false);
        await AppendAcceptedEventAsync(
            order.Id,
            matchedAttempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            evidence,
            ct).ConfigureAwait(false);
    }

    private async Task AddAdminReviewNotificationsAsync(
        PaymentOrder order,
        PaymentReviewReasonCode reason,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var adminUserIds = await _paymentAdminRecipientRepository
            .ListActiveAdminUserIdsAsync(ct)
            .ConfigureAwait(false);
        foreach (var adminUserId in adminUserIds)
        {
            var admin = await _userRepository.GetByIdAsync(adminUserId, ct).ConfigureAwait(false);
            var text = NotificationTextLocalizer.FormatDepositPaymentRequiresReview(
                admin?.PreferredLanguage ?? DefaultLanguage,
                order.Id,
                reason.ToString());
            await PaymentNotificationDispatcher.AddInTransactionAsync(
                _notificationRepository,
                adminUserId,
                NotificationType.DepositPaymentRequiresReview,
                text.Title,
                text.Body,
                NotificationTargetType.PaymentOrder,
                order.Id,
                now,
                ct).ConfigureAwait(false);

            pendingPushes.Add(new PendingPush(
                adminUserId,
                NotificationType.DepositPaymentRequiresReview,
                text.Title,
                text.Body,
                order.Id));
        }
    }

    private async Task AppendRejectedAuthAsync(
        string payloadSha256,
        DateTime now,
        CancellationToken ct)
    {
        var rejected = PaymentWebhookEvent.CreateRejectedAuth(
            Guid.NewGuid().ToString("N"),
            _paymentProvider.Provider,
            payloadSha256,
            now);
        await _paymentWebhookEventRepository
            .TryAppendAsync(rejected, ct)
            .ConfigureAwait(false);
    }

    private async Task AppendAcceptedEventAsync(
        string? paymentOrderId,
        string? paymentAttemptId,
        PaymentWebhookProcessingStatus processingStatus,
        string? noteCode,
        WebhookEvidence evidence,
        CancellationToken ct)
    {
        var payload = evidence.Payload;
        var webhookEvent = PaymentWebhookEvent.CreateAccepted(
            id: Guid.NewGuid().ToString("N"),
            provider: _paymentProvider.Provider,
            providerEventKey: evidence.EventKey,
            payloadSha256: evidence.PayloadSha256,
            paymentOrderId: paymentOrderId,
            paymentAttemptId: paymentAttemptId,
            processingStatus: processingStatus,
            providerNotificationType: payload.NotificationType,
            providerOrderInvoiceNumber: payload.Order.OrderInvoiceNumber,
            providerTransactionRef: payload.Transaction.TransactionId,
            providerOrderStatus: payload.Order.OrderStatus,
            providerTransactionStatus: payload.Transaction.TransactionStatus,
            reportedAmountRaw: payload.Order.OrderAmount,
            reportedCurrency: payload.Order.OrderCurrency,
            noteCode: noteCode,
            receivedAtUtc: evidence.Now,
            processedAtUtc: evidence.Now);

        var appended = await _paymentWebhookEventRepository
            .TryAppendAsync(webhookEvent, ct)
            .ConfigureAwait(false);
        if (!appended)
        {
            throw new ConcurrencyConflictException(
                $"Payment webhook event '{evidence.EventKey}' was already accepted concurrently.");
        }
    }

    private async Task DispatchPendingPushesAsync(
        IReadOnlyList<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        foreach (var push in pendingPushes)
        {
            await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
                _deviceRegistrationRepository,
                _pushPort,
                push.RecipientUserId,
                push.Type,
                push.Title,
                push.Body,
                NotificationTargetType.PaymentOrder,
                push.TargetId,
                ct).ConfigureAwait(false);
        }
    }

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
        if (order is null || !IsActiveOrder(order.Status))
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
        if (!IsVnd(lookup.ReportedCurrency))
        {
            return PaymentReviewReasonCode.CurrencyMismatch;
        }

        if (!TryParseVndAmount(lookup.ReportedAmountRaw, out var reportedAmount) ||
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

        return IsOpenAttempt(matchedAttempt.Status)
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
        await AddSuccessNotificationsAsync(order, room, now, pendingPushes, ct).ConfigureAwait(false);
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
        await AddAdminReviewNotificationsAsync(order, reason, now, pendingPushes, ct).ConfigureAwait(false);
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
        var openMatchedAttemptId = matchedAttempt is not null && IsOpenAttempt(matchedAttempt.Status)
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

    private async Task AddSuccessNotificationsAsync(
        PaymentOrder order,
        Room room,
        DateTime now,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var payer = await _userRepository.GetByIdAsync(order.PayerUserId, ct).ConfigureAwait(false);
        var landlord = await _userRepository.GetByIdAsync(room.LandlordId, ct).ConfigureAwait(false);
        var payerText = NotificationTextLocalizer.FormatDepositPaymentSucceeded(
            payer?.PreferredLanguage ?? DefaultLanguage,
            room.Title,
            order.AmountVnd);
        var landlordText = NotificationTextLocalizer.FormatRoomDepositReceived(
            landlord?.PreferredLanguage ?? DefaultLanguage,
            room.Title,
            order.AmountVnd);

        await PaymentNotificationDispatcher.AddInTransactionAsync(
            _notificationRepository,
            order.PayerUserId,
            NotificationType.DepositPaymentSucceeded,
            payerText.Title,
            payerText.Body,
            NotificationTargetType.PaymentOrder,
            order.Id,
            now,
            ct).ConfigureAwait(false);
        await PaymentNotificationDispatcher.AddInTransactionAsync(
            _notificationRepository,
            room.LandlordId,
            NotificationType.RoomDepositReceived,
            landlordText.Title,
            landlordText.Body,
            NotificationTargetType.PaymentOrder,
            order.Id,
            now,
            ct).ConfigureAwait(false);

        pendingPushes.Add(new PendingPush(
            order.PayerUserId,
            NotificationType.DepositPaymentSucceeded,
            payerText.Title,
            payerText.Body,
            order.Id));
        pendingPushes.Add(new PendingPush(
            room.LandlordId,
            NotificationType.RoomDepositReceived,
            landlordText.Title,
            landlordText.Body,
            order.Id));
    }

    private static bool IsActiveOrder(PaymentOrderStatus status) =>
        status is PaymentOrderStatus.Created or PaymentOrderStatus.Pending;

    private static bool IsOpenAttempt(PaymentAttemptStatus status) =>
        status is PaymentAttemptStatus.Initiated or PaymentAttemptStatus.Launched;

    private static (string NotificationType, string EventKey) ValidateNormalizedPayload(
        SepayIpnRequest payload)
    {
        var notificationType = payload.NotificationType?.Trim();
        if (notificationType != OrderPaidNotificationType &&
            notificationType != TransactionVoidNotificationType)
        {
            throw new DomainValidationException(
                "Unsupported payment webhook notification type.",
                ProblemCodes.ValidationFailed);
        }

        var eventKey = payload.NotificationId?.Trim();
        if (string.IsNullOrEmpty(eventKey))
        {
            throw new DomainValidationException(
                "Payment webhook notification id is required.",
                ProblemCodes.ValidationFailed);
        }

        if (payload.Order is null || payload.Transaction is null)
        {
            throw new DomainValidationException(
                "Malformed payment webhook payload.",
                ProblemCodes.ValidationFailed);
        }

        return (notificationType, eventKey);
    }

    private static bool HasReferenceConflict(
        PaymentOrder selectedOrder,
        PaymentAttempt? matchedAttempt,
        PaymentOrder? orderByInvoice,
        PaymentOrder? orderByTransaction,
        string txRef)
    {
        if (orderByTransaction is not null)
        {
            if (orderByInvoice is not null &&
                !string.Equals(orderByTransaction.Id, orderByInvoice.Id, StringComparison.Ordinal))
            {
                return true;
            }

            if (!string.Equals(orderByTransaction.Id, selectedOrder.Id, StringComparison.Ordinal))
            {
                return true;
            }
        }

        var matchedAttemptId = matchedAttempt?.Id;
        var hasConflictingAttemptReference = selectedOrder.Attempts.Any(attempt =>
            !string.Equals(attempt.Id, matchedAttemptId, StringComparison.Ordinal) &&
            attempt.ProviderTransactionRef is not null &&
            string.Equals(attempt.ProviderTransactionRef, txRef, StringComparison.Ordinal));
        if (hasConflictingAttemptReference)
        {
            return true;
        }

        return matchedAttempt?.ProviderTransactionRef is not null &&
            !string.Equals(matchedAttempt.ProviderTransactionRef, txRef, StringComparison.Ordinal);
    }

    private static bool IsVnd(string? currency) =>
        string.Equals(currency?.Trim(), ExpectedCurrency, StringComparison.OrdinalIgnoreCase);

    private static bool TryParseVndAmount(string? rawAmount, out long amount)
    {
        amount = 0;
        var trimmed = rawAmount?.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
            long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out amount);
    }

    private sealed record WebhookEvidence(
        SepayIpnRequest Payload,
        string NotificationType,
        string EventKey,
        string PayloadSha256,
        DateTime Now);

    private sealed record ReconciliationLookup(
        PaymentAttempt Attempt,
        PaymentProviderOrderLookupResult Lookup);

    private sealed record ReconciliationDecision(
        ReconciliationLookup? Decisive,
        PaymentReviewReasonCode? ForcedReviewReason);

    private sealed record PendingPush(
        string RecipientUserId,
        NotificationType Type,
        string Title,
        string Body,
        string TargetId);
}
