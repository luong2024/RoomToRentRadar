using System.Globalization;
using System.Text.Json;
using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Application.Mappers;
using RoomToRentRadar.Application.Payments;
using RoomToRentRadar.Application.UseCases.Admin;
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
/// <c>operationId: resolvePaymentOrderReview</c> (UC-57, BR-PAY-14): Admin resolves a
/// <c>RequiresReview</c> payment order under strong <c>If-Match</c>. <c>ConfirmSucceeded</c> checks
/// review-reason, room and hold eligibility inside the same <c>BEGIN IMMEDIATE</c> transaction and
/// applies the atomic success effects; <c>ResolveOffline</c> requires a 5..500 note and never mutates
/// the room. Post-commit audit, notification and push side effects are best-effort.
/// </summary>
public sealed class ResolvePaymentOrderReviewUseCase : IResolvePaymentOrderReviewUseCase
{
    private readonly IPaymentOrderRepository _paymentOrderRepository;
    private readonly IPaymentWebhookEventRepository _paymentWebhookEventRepository;
    private readonly IRoomRepository _roomRepository;
    private readonly IUserRepository _userRepository;
    private readonly INotificationRepository _notificationRepository;
    private readonly IDeviceRegistrationRepository _deviceRegistrationRepository;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IPushNotificationPort _pushPort;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IClock _clock;

    public ResolvePaymentOrderReviewUseCase(
        IPaymentOrderRepository paymentOrderRepository,
        IPaymentWebhookEventRepository paymentWebhookEventRepository,
        IRoomRepository roomRepository,
        IUserRepository userRepository,
        INotificationRepository notificationRepository,
        IDeviceRegistrationRepository deviceRegistrationRepository,
        IAuditLogRepository auditLogRepository,
        IPushNotificationPort pushNotificationPort,
        IUnitOfWork unitOfWork,
        IClock clock)
    {
        ArgumentNullException.ThrowIfNull(paymentOrderRepository);
        ArgumentNullException.ThrowIfNull(paymentWebhookEventRepository);
        ArgumentNullException.ThrowIfNull(roomRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(deviceRegistrationRepository);
        ArgumentNullException.ThrowIfNull(auditLogRepository);
        ArgumentNullException.ThrowIfNull(pushNotificationPort);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(clock);

        _paymentOrderRepository = paymentOrderRepository;
        _paymentWebhookEventRepository = paymentWebhookEventRepository;
        _roomRepository = roomRepository;
        _userRepository = userRepository;
        _notificationRepository = notificationRepository;
        _deviceRegistrationRepository = deviceRegistrationRepository;
        _auditLogRepository = auditLogRepository;
        _pushPort = pushNotificationPort;
        _unitOfWork = unitOfWork;
        _clock = clock;
    }

    public async Task<VersionedPaymentResult<AdminPaymentOrderDetailDto>> ExecuteAsync(
        ResolvePaymentOrderReviewCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var adminUserId = RequireNonEmpty(command.AdminUserId, "Admin user id is required.");
        var paymentOrderId = RequireNonEmpty(command.PaymentOrderId, "Payment order id is required.");
        var request = command.Request
            ?? throw new DomainValidationException(
                "Payment review resolution request is required.",
                ProblemCodes.ValidationFailed);
        if (!Enum.IsDefined(request.Action))
        {
            throw new DomainValidationException(
                "Unsupported payment review resolution action.",
                ProblemCodes.ValidationFailed);
        }

        var expectedVersion = StrongIfMatchParser.ParseRequiredVersion(command.IfMatch);

        var now = _clock.UtcNow;
        ReviewResolutionOutcome? outcome = null;

        await _unitOfWork.ExecuteAsync(
            async innerCt =>
            {
                var order = await _paymentOrderRepository
                    .GetByIdAsync(paymentOrderId, innerCt)
                    .ConfigureAwait(false)
                    ?? throw new EntityNotFoundException(ProblemCodes.NotFound);

                if (order.Version != expectedVersion)
                {
                    throw new EtagMismatchException(
                        $"If-Match '\"{expectedVersion}\"' does not match the current payment order version {order.Version}.");
                }

                if (order.Status != PaymentOrderStatus.RequiresReview)
                {
                    throw new PaymentConflictException(
                        $"Payment order '{order.Id}' cannot resolve review from status {order.Status}.",
                        ProblemCodes.PaymentInvalidState);
                }

                var webhookEvents = await _paymentWebhookEventRepository
                    .ListByOrderIdAsync(order.Id, innerCt)
                    .ConfigureAwait(false);

                outcome = request.Action == PaymentReviewResolutionAction.ConfirmSucceeded
                    ? await ConfirmResolutionAsync(order, request, adminUserId, webhookEvents, now, innerCt)
                        .ConfigureAwait(false)
                    : await ResolveOfflineResolutionAsync(order, request, adminUserId, webhookEvents, now, innerCt)
                        .ConfigureAwait(false);
            },
            ct).ConfigureAwait(false);

        var resolution = outcome
            ?? throw new InvalidOperationException("Payment review resolution finished without a result.");
        var actionName = request.Action.ToString();
        await WriteAuditAsync(
            resolution.OrderId,
            actionName,
            resolution.Status,
            resolution.ReviewReason,
            adminUserId,
            now,
            ct).ConfigureAwait(false);
        await DispatchReviewResolvedAsync(
            resolution.OrderId,
            actionName,
            resolution.PayerUserId,
            resolution.PayerLanguage,
            now,
            ct).ConfigureAwait(false);

        if (request.Action == PaymentReviewResolutionAction.ConfirmSucceeded)
        {
            await PushSuccessNotificationsAsync(
                resolution.OrderId,
                resolution.PayerUserId,
                resolution.LandlordUserId,
                resolution.PayerSuccessText,
                resolution.LandlordSuccessText,
                ct).ConfigureAwait(false);
        }
        else if (resolution.ReviewReason == PaymentReviewReasonCode.TransactionVoid &&
            resolution.LandlordUserId is not null)
        {
            await DispatchReviewResolvedAsync(
                resolution.OrderId,
                actionName,
                resolution.LandlordUserId,
                resolution.LandlordLanguage ?? "en",
                now,
                ct).ConfigureAwait(false);
        }

        return resolution.Result;
    }

    private async Task<ReviewResolutionOutcome> ConfirmResolutionAsync(
        PaymentOrder order,
        ResolvePaymentReviewRequest request,
        string adminUserId,
        IReadOnlyList<PaymentWebhookEvent> webhookEvents,
        DateTime now,
        CancellationToken ct)
    {
        var confirmation = await ConfirmSucceededAsync(
            order, request, adminUserId, webhookEvents, now, ct).ConfigureAwait(false);
        return new ReviewResolutionOutcome(
            Result: new VersionedPaymentResult<AdminPaymentOrderDetailDto>(
                PaymentMapper.ToAdminDetail(order, webhookEvents),
                order.Version),
            OrderId: order.Id,
            PayerUserId: order.PayerUserId,
            Status: order.Status,
            ReviewReason: order.ReviewReasonCode,
            PayerLanguage: confirmation.PayerLanguage,
            LandlordUserId: confirmation.LandlordUserId,
            LandlordLanguage: confirmation.LandlordLanguage,
            PayerSuccessText: confirmation.PayerSuccessText,
            LandlordSuccessText: confirmation.LandlordSuccessText);
    }

    private async Task<ReviewResolutionOutcome> ResolveOfflineResolutionAsync(
        PaymentOrder order,
        ResolvePaymentReviewRequest request,
        string adminUserId,
        IReadOnlyList<PaymentWebhookEvent> webhookEvents,
        DateTime now,
        CancellationToken ct)
    {
        var offline = await ResolveOfflineAsync(order, request, adminUserId, now, ct).ConfigureAwait(false);
        return new ReviewResolutionOutcome(
            Result: new VersionedPaymentResult<AdminPaymentOrderDetailDto>(
                PaymentMapper.ToAdminDetail(order, webhookEvents),
                order.Version),
            OrderId: order.Id,
            PayerUserId: order.PayerUserId,
            Status: order.Status,
            ReviewReason: order.ReviewReasonCode,
            PayerLanguage: offline.PayerLanguage,
            LandlordUserId: offline.LandlordUserId,
            LandlordLanguage: offline.LandlordLanguage,
            PayerSuccessText: null,
            LandlordSuccessText: null);
    }

    private async Task<(
        string PayerLanguage,
        string LandlordUserId,
        string LandlordLanguage,
        (string Title, string Body) PayerSuccessText,
        (string Title, string Body) LandlordSuccessText)> ConfirmSucceededAsync(
        PaymentOrder order,
        ResolvePaymentReviewRequest request,
        string adminUserId,
        IReadOnlyList<PaymentWebhookEvent> webhookEvents,
        DateTime now,
        CancellationToken ct)
    {
        EnsureConfirmEligibleReviewReason(order);

        var room = await _roomRepository.GetByIdAsync(order.RoomId, ct).ConfigureAwait(false);
        if (room is null || room.Status != ListingStatus.Available)
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' cannot be confirmed because room '{order.RoomId}' is not available.",
                ProblemCodes.PaymentInvalidState);
        }

        var hasCompetingActiveOrder = await _paymentOrderRepository
            .HasActiveOrderForRoomAsync(order.RoomId, excludePaymentOrderId: order.Id, ct)
            .ConfigureAwait(false);
        if (hasCompetingActiveOrder)
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' cannot be confirmed because another active order holds room '{order.RoomId}'.",
                ProblemCodes.PaymentInvalidState);
        }

        var (matchedAttemptId, providerTransactionRef, matchedEvent) = SelectMatchedAttempt(order, webhookEvents);
        EnsureMatchedEventEvidenceMatches(order, matchedEvent);
        order.ConfirmReviewSucceeded(matchedAttemptId, providerTransactionRef, adminUserId, request.Note, now);

        room.MarkRented();
        await _roomRepository.UpdateAsync(room, ct).ConfigureAwait(false);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);

        var payer = await _userRepository.GetByIdAsync(order.PayerUserId, ct).ConfigureAwait(false);
        var landlord = await _userRepository.GetByIdAsync(room.LandlordId, ct).ConfigureAwait(false);
        var payerLanguage = payer?.PreferredLanguage ?? "en";
        var landlordLanguage = landlord?.PreferredLanguage ?? "en";

        var payerText = NotificationTextLocalizer.FormatDepositPaymentSucceeded(
            payerLanguage, room.Title, order.AmountVnd);
        var landlordText = NotificationTextLocalizer.FormatRoomDepositReceived(
            landlordLanguage, room.Title, order.AmountVnd);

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

        return (payerLanguage, room.LandlordId, landlordLanguage, payerText, landlordText);
    }

    private static void EnsureConfirmEligibleReviewReason(PaymentOrder order)
    {
        var isEligible = order.ReviewReasonCode is PaymentReviewReasonCode.LatePayment
            or PaymentReviewReasonCode.RoomUnavailable
            or PaymentReviewReasonCode.UnmatchedReference
            or PaymentReviewReasonCode.ContradictoryEvidence;
        if (!isEligible)
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' with review reason '{order.ReviewReasonCode?.ToString() ?? "none"}' cannot be confirmed as succeeded.",
                ProblemCodes.PaymentInvalidState);
        }
    }

    private static (
        string AttemptId,
        string? ProviderTransactionRef,
        PaymentWebhookEvent? MatchedEvent) SelectMatchedAttempt(
        PaymentOrder order,
        IReadOnlyList<PaymentWebhookEvent> webhookEvents)
    {
        var attemptIds = order.Attempts
            .Select(attempt => attempt.Id)
            .ToHashSet(StringComparer.Ordinal);
        var matchedEvent = webhookEvents
            .Where(webhookEvent =>
                webhookEvent.AuthenticationResult == PaymentWebhookAuthenticationResult.Accepted &&
                webhookEvent.PaymentAttemptId is not null &&
                attemptIds.Contains(webhookEvent.PaymentAttemptId))
            .LastOrDefault();
        if (matchedEvent?.PaymentAttemptId is not null)
        {
            return (matchedEvent.PaymentAttemptId, matchedEvent.ProviderTransactionRef, matchedEvent);
        }

        var fallbackAttempt = order.Attempts
            .OrderByDescending(attempt => attempt.AttemptNumber)
            .FirstOrDefault();
        if (fallbackAttempt is null)
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' has no payment attempt to confirm.",
                ProblemCodes.PaymentInvalidState);
        }

        return (fallbackAttempt.Id, null, null);
    }

    private static void EnsureMatchedEventEvidenceMatches(PaymentOrder order, PaymentWebhookEvent? matchedEvent)
    {
        if (matchedEvent is null)
        {
            return;
        }

        var reportedCurrency = matchedEvent.ReportedCurrency;
        if (!string.IsNullOrWhiteSpace(reportedCurrency) &&
            !string.Equals(reportedCurrency.Trim(), "VND", StringComparison.OrdinalIgnoreCase))
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' cannot be confirmed because the matched webhook evidence reports currency '{reportedCurrency}' instead of VND.",
                ProblemCodes.PaymentInvalidState);
        }

        var reportedAmountRaw = matchedEvent.ReportedAmountRaw;
        if (!string.IsNullOrWhiteSpace(reportedAmountRaw) &&
            !IsMatchingPositiveAmount(reportedAmountRaw, order.AmountVnd))
        {
            throw new PaymentConflictException(
                $"Payment order '{order.Id}' cannot be confirmed because the matched webhook evidence reports amount '{reportedAmountRaw}' instead of {order.AmountVnd} VND.",
                ProblemCodes.PaymentInvalidState);
        }
    }

    private static bool IsMatchingPositiveAmount(string reportedAmountRaw, long expectedAmountVnd)
    {
        var trimmed = reportedAmountRaw.Trim();
        return long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out var reportedAmount) &&
            reportedAmount > 0 &&
            reportedAmount == expectedAmountVnd;
    }

    private async Task<(string PayerLanguage, string? LandlordUserId, string? LandlordLanguage)> ResolveOfflineAsync(
        PaymentOrder order,
        ResolvePaymentReviewRequest request,
        string adminUserId,
        DateTime now,
        CancellationToken ct)
    {
        order.ResolveReviewOffline(adminUserId, request.Note ?? string.Empty, now);
        await _paymentOrderRepository.UpdateAsync(order, ct).ConfigureAwait(false);

        var payer = await _userRepository.GetByIdAsync(order.PayerUserId, ct).ConfigureAwait(false);
        var payerLanguage = payer?.PreferredLanguage ?? "en";

        string? landlordUserId = null;
        string? landlordLanguage = null;
        if (order.ReviewReasonCode == PaymentReviewReasonCode.TransactionVoid)
        {
            var room = await _roomRepository.GetByIdAsync(order.RoomId, ct).ConfigureAwait(false);
            if (room is not null)
            {
                var landlord = await _userRepository.GetByIdAsync(room.LandlordId, ct).ConfigureAwait(false);
                landlordUserId = room.LandlordId;
                landlordLanguage = landlord?.PreferredLanguage ?? "en";
            }
        }

        return (payerLanguage, landlordUserId, landlordLanguage);
    }

    private async Task WriteAuditAsync(
        string orderId,
        string actionName,
        PaymentOrderStatus newStatus,
        PaymentReviewReasonCode? reviewReasonCode,
        string adminUserId,
        DateTime now,
        CancellationToken ct)
    {
        var detailsJson = JsonSerializer.Serialize(new
        {
            action = actionName,
            previousStatus = PaymentOrderStatus.RequiresReview.ToString(),
            newStatus = newStatus.ToString(),
            reviewReasonCode = reviewReasonCode?.ToString()
        });

        await ModerationAuditWriter.WriteEntityAsync(
            _auditLogRepository,
            action: "PAYMENT_REVIEW_RESOLVED",
            adminUserId: adminUserId,
            entityType: "PaymentOrder",
            entityId: orderId,
            utcNow: now,
            detailsJson: detailsJson,
            ct: ct).ConfigureAwait(false);
    }

    private Task DispatchReviewResolvedAsync(
        string orderId,
        string actionName,
        string recipientUserId,
        string recipientLanguage,
        DateTime now,
        CancellationToken ct)
    {
        var (title, body) = NotificationTextLocalizer.FormatDepositReviewResolved(
            recipientLanguage, orderId, actionName);

        return PaymentNotificationDispatcher.DispatchPostCommitAsync(
            _notificationRepository,
            _deviceRegistrationRepository,
            _pushPort,
            recipientUserId,
            NotificationType.DepositReviewResolved,
            title,
            body,
            NotificationTargetType.PaymentOrder,
            orderId,
            now,
            ct);
    }

    private async Task PushSuccessNotificationsAsync(
        string orderId,
        string payerUserId,
        string? landlordUserId,
        (string Title, string Body)? payerSuccessText,
        (string Title, string Body)? landlordSuccessText,
        CancellationToken ct)
    {
        if (payerSuccessText is { } payerText)
        {
            await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
                _deviceRegistrationRepository,
                _pushPort,
                payerUserId,
                NotificationType.DepositPaymentSucceeded,
                payerText.Title,
                payerText.Body,
                NotificationTargetType.PaymentOrder,
                orderId,
                ct).ConfigureAwait(false);
        }

        if (landlordUserId is not null && landlordSuccessText is { } landlordText)
        {
            await PaymentNotificationDispatcher.DispatchPushOnlyAsync(
                _deviceRegistrationRepository,
                _pushPort,
                landlordUserId,
                NotificationType.RoomDepositReceived,
                landlordText.Title,
                landlordText.Body,
                NotificationTargetType.PaymentOrder,
                orderId,
                ct).ConfigureAwait(false);
        }
    }

    private static string RequireNonEmpty(string? value, string message)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException(message, ProblemCodes.ValidationFailed);
        }

        return trimmed;
    }
}
