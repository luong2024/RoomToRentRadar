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

/// <summary>
/// <c>operationId: receiveSepayPaymentNotification</c> (UC-55, BR-PAY-09..11, ADR-016 §7-8):
/// verifies auth before any parsing/normalization, dedupes accepted events, correlates known orders,
/// applies verified success (order + attempt + room + bilingual notifications) or flags evidence for
/// Admin review, and dispatches push notifications only after the transaction commits.
/// </summary>
public sealed class ProcessSepayWebhookUseCase : IProcessSepayWebhookUseCase
{
    private const string OrderPaidNotificationType = "ORDER_PAID";
    private const string TransactionVoidNotificationType = "TRANSACTION_VOID";
    private const string CapturedOrderStatus = "CAPTURED";
    private const string ApprovedTransactionStatus = "APPROVED";
    private const string UnmatchedReferenceNote = "UnmatchedReference";

    private readonly IPaymentProviderPort _paymentProvider;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;
    private readonly PaymentEvidenceNotifier _notifier;

    public ProcessSepayWebhookUseCase(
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

    public async Task<SepayIpnAckDto> ExecuteAsync(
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

        await _notifier.DispatchPendingPushesAsync(pendingPushes, ct).ConfigureAwait(false);

        return acknowledgement
            ?? throw new InvalidOperationException(
                "Payment webhook processing finished without a result.");
    }

    private async Task<SepayIpnAckDto> ProcessInTransactionAsync(
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var existing = await _paymentWebhookEventRepository
            .GetByProviderEventKeyAsync(_paymentProvider.Provider, evidence.EventKey, ct)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return new SepayIpnAckDto(
                true,
                PaymentWebhookProcessingStatus.DuplicateIgnored,
                existing.PaymentOrderId);
        }

        var correlation = await CorrelateOrderAsync(evidence.Payload, ct).ConfigureAwait(false);
        if (correlation.Order is not { } order)
        {
            return await RecordUnmatchedOrderAsync(evidence, ct).ConfigureAwait(false);
        }

        if (order.Status is PaymentOrderStatus.RequiresReview or PaymentOrderStatus.ResolvedOffline)
        {
            return await RecordReviewStateEventAsync(order, correlation.MatchedAttempt, evidence, ct)
                .ConfigureAwait(false);
        }

        if (IsTransactionVoid(evidence))
        {
            return await HandleTransactionVoidAsync(order, correlation, evidence, pendingPushes, ct)
                .ConfigureAwait(false);
        }

        if (order.Status == PaymentOrderStatus.Succeeded)
        {
            return await HandleSucceededOrderEvidenceAsync(order, correlation, evidence, pendingPushes, ct)
                .ConfigureAwait(false);
        }

        var evidenceReviewReason = EvaluateOrderPaidEvidenceReason(
            order,
            correlation.MatchedAttempt,
            correlation.HasConflict,
            evidence.Payload,
            correlation.TxRef);
        if (evidenceReviewReason is not null)
        {
            return await FlagForReviewAsync(
                order,
                correlation.MatchedAttempt,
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
                correlation.MatchedAttempt,
                PaymentReviewReasonCode.LatePayment,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        return await ProcessActiveOrderPaidAsync(
            order,
            correlation.MatchedAttempt!,
            correlation.TxRef,
            evidence,
            pendingPushes,
            ct).ConfigureAwait(false);
    }

    private async Task<OrderCorrelation> CorrelateOrderAsync(SepayIpnRequest payload, CancellationToken ct)
    {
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
            return new OrderCorrelation(Order: null, MatchedAttempt: null, txRef, HasConflict: false);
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
        return new OrderCorrelation(order, matchedAttempt, txRef, hasConflict);
    }

    private async Task<SepayIpnAckDto> RecordUnmatchedOrderAsync(
        WebhookEvidence evidence,
        CancellationToken ct)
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

    private async Task<SepayIpnAckDto> RecordReviewStateEventAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        WebhookEvidence evidence,
        CancellationToken ct)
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

    private static bool IsTransactionVoid(WebhookEvidence evidence) =>
        string.Equals(
            evidence.NotificationType,
            TransactionVoidNotificationType,
            StringComparison.Ordinal);

    private async Task<SepayIpnAckDto> HandleTransactionVoidAsync(
        PaymentOrder order,
        OrderCorrelation correlation,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        // Succeeded only accepts TransactionVoid as its review reason (ADR-016); conflicting
        // references are still void evidence rather than an unsupported review reason.
        var reason = order.Status == PaymentOrderStatus.Succeeded || !correlation.HasConflict
            ? PaymentReviewReasonCode.TransactionVoid
            : PaymentReviewReasonCode.UnmatchedReference;
        return await FlagForReviewAsync(
            order,
            correlation.MatchedAttempt,
            reason,
            evidence,
            pendingPushes,
            ct).ConfigureAwait(false);
    }

    private async Task<SepayIpnAckDto> HandleSucceededOrderEvidenceAsync(
        PaymentOrder order,
        OrderCorrelation correlation,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var conflictReason = EvaluateSucceededOrderPaidEvidenceReason(
            order,
            correlation.MatchedAttempt,
            correlation.HasConflict,
            evidence.Payload,
            correlation.TxRef);
        if (conflictReason is not null)
        {
            return await RecordSucceededOrderEvidenceConflictAsync(
                order,
                correlation.MatchedAttempt,
                conflictReason.Value,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        await AppendAcceptedEventAsync(
            order.Id,
            correlation.MatchedAttempt?.Id,
            PaymentWebhookProcessingStatus.DuplicateIgnored,
            noteCode: null,
            evidence,
            ct).ConfigureAwait(false);
        return new SepayIpnAckDto(
            true,
            PaymentWebhookProcessingStatus.DuplicateIgnored,
            order.Id);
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

        if (!PaymentEvidenceRules.IsVnd(payload.Order.OrderCurrency) ||
            !PaymentEvidenceRules.IsVnd(payload.Transaction.TransactionCurrency))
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
        if (PaymentEvidenceRules.IsActiveOrder(order.Status) &&
            !PaymentEvidenceRules.IsOpenAttempt(matchedAttempt.Status))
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
            !PaymentEvidenceRules.IsVnd(payload.Order.OrderCurrency) ||
            !PaymentEvidenceRules.IsVnd(payload.Transaction.TransactionCurrency) ||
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
        PaymentEvidenceRules.TryParseVndAmount(payload.Order.OrderAmount, out var reportedOrderAmount) &&
        PaymentEvidenceRules.TryParseVndAmount(payload.Transaction.TransactionAmount, out var reportedTransactionAmount) &&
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
        await _notifier.AddAdminReviewNotificationsAsync(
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
        await _notifier.AddAdminReviewNotificationsAsync(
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

        await _notifier.AddSuccessNotificationsAsync(order, room, now, pendingPushes, ct).ConfigureAwait(false);
        await AppendAcceptedEventAsync(
            order.Id,
            matchedAttempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            evidence,
            ct).ConfigureAwait(false);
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
}
