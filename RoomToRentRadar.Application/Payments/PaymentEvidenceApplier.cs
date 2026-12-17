using System.Globalization;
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
            var reason = hasConflict
                ? PaymentReviewReasonCode.UnmatchedReference
                : PaymentReviewReasonCode.TransactionVoid;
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

        if (hasConflict)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.UnmatchedReference,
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
            matchedAttempt,
            txRef,
            evidence,
            pendingPushes,
            ct).ConfigureAwait(false);
    }

    private async Task<SepayIpnAckDto> ProcessActiveOrderPaidAsync(
        PaymentOrder order,
        PaymentAttempt? matchedAttempt,
        string txRef,
        WebhookEvidence evidence,
        List<PendingPush> pendingPushes,
        CancellationToken ct)
    {
        var payload = evidence.Payload;
        if (matchedAttempt is null)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.UnmatchedReference,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (!IsVnd(payload.Order.OrderCurrency) || !IsVnd(payload.Transaction.TransactionCurrency))
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.CurrencyMismatch,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (!TryParseVndAmount(payload.Order.OrderAmount, out var orderAmount) ||
            !TryParseVndAmount(payload.Transaction.TransactionAmount, out var transactionAmount) ||
            orderAmount != order.AmountVnd ||
            transactionAmount != order.AmountVnd)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.AmountMismatch,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (!string.Equals(
                payload.Order.OrderStatus?.Trim(),
                CapturedOrderStatus,
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                payload.Transaction.TransactionStatus?.Trim(),
                ApprovedTransactionStatus,
                StringComparison.OrdinalIgnoreCase))
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.ContradictoryEvidence,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

        if (txRef.Length == 0)
        {
            return await FlagForReviewAsync(
                order,
                matchedAttempt,
                PaymentReviewReasonCode.ContradictoryEvidence,
                evidence,
                pendingPushes,
                ct).ConfigureAwait(false);
        }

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

        await AppendAcceptedEventAsync(
            order.Id,
            matchedAttempt.Id,
            PaymentWebhookProcessingStatus.Applied,
            noteCode: null,
            evidence,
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

    private sealed record PendingPush(
        string RecipientUserId,
        NotificationType Type,
        string Title,
        string Body,
        string TargetId);
}
