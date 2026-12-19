using RoomToRentRadar.Application.Localization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// Shared notification and push side effects for verified payment evidence (BR-PAY-10/11/14,
/// BR-I18N-04): localizes inbox rows inside the caller's transaction, queues FCM pushes for after
/// commit, and dispatches them best-effort (templates never fail the payment operation).
/// </summary>
public sealed class PaymentEvidenceNotifier
{
    private const string DefaultLanguage = "en";

    private readonly INotificationRepository _notificationRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPaymentAdminRecipientRepository _paymentAdminRecipientRepository;
    private readonly IDeviceRegistrationRepository _deviceRegistrationRepository;
    private readonly IPushNotificationPort _pushPort;

    public PaymentEvidenceNotifier(
        INotificationRepository notificationRepository,
        IUserRepository userRepository,
        IPaymentAdminRecipientRepository paymentAdminRecipientRepository,
        IDeviceRegistrationRepository deviceRegistrationRepository,
        IPushNotificationPort pushPort)
    {
        ArgumentNullException.ThrowIfNull(notificationRepository);
        ArgumentNullException.ThrowIfNull(userRepository);
        ArgumentNullException.ThrowIfNull(paymentAdminRecipientRepository);
        ArgumentNullException.ThrowIfNull(deviceRegistrationRepository);
        ArgumentNullException.ThrowIfNull(pushPort);

        _notificationRepository = notificationRepository;
        _userRepository = userRepository;
        _paymentAdminRecipientRepository = paymentAdminRecipientRepository;
        _deviceRegistrationRepository = deviceRegistrationRepository;
        _pushPort = pushPort;
    }

    public async Task AddAdminReviewNotificationsAsync(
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

    public async Task AddSuccessNotificationsAsync(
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

    public async Task DispatchPendingPushesAsync(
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
}

public sealed record PendingPush(
    string RecipientUserId,
    NotificationType Type,
    string Title,
    string Body,
    string TargetId);
