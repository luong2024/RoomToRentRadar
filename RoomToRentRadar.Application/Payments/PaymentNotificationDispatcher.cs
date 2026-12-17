using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Payments;

/// <summary>
/// Payment notification delivery helpers (BR-PAY-10/11/14, BR-I18N-04). The inbox row is written inside the
/// caller's ambient transaction so a business rollback also discards it; FCM pushes run post-commit as
/// best-effort side effects that never fail the payment operation and delete invalid device tokens.
/// </summary>
internal static class PaymentNotificationDispatcher
{
    /// <summary>
    /// Inserts the localized inbox notification inside the active unit of work. Exceptions propagate so the
    /// atomic payment transaction rolls back.
    /// </summary>
    public static async Task AddInTransactionAsync(
        INotificationRepository repo,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        var notification = Notification.Create(
            id: Guid.NewGuid().ToString("N"),
            userId: recipientUserId,
            type: type,
            title: title,
            body: body,
            targetType: targetType,
            targetId: targetId,
            utcNow: utcNow);

        await repo.AddAsync(notification, ct).ConfigureAwait(false);
    }

    /// <summary>Best-effort post-commit push-only delivery for notifications persisted inside a transaction.</summary>
    public static async Task DispatchPushOnlyAsync(
        IDeviceRegistrationRepository deviceRepo,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        CancellationToken ct = default)
    {
        try
        {
            await SendPushCoreAsync(
                deviceRepo,
                pushPort,
                recipientUserId,
                type,
                title,
                body,
                targetType,
                targetId,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Payment push notification '{0}' for target '{1}:{2}' failed: {3}",
                type, targetType, targetId, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Best-effort post-commit inbox insert plus push. If the insert fails no push is attempted; failures are
    /// swallowed so the already-committed payment result stands.
    /// </summary>
    public static async Task DispatchPostCommitAsync(
        INotificationRepository notificationRepo,
        IDeviceRegistrationRepository deviceRepo,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        try
        {
            var notification = Notification.Create(
                id: Guid.NewGuid().ToString("N"),
                userId: recipientUserId,
                type: type,
                title: title,
                body: body,
                targetType: targetType,
                targetId: targetId,
                utcNow: utcNow);

            await notificationRepo.AddAsync(notification, ct).ConfigureAwait(false);
            await SendPushCoreAsync(
                deviceRepo,
                pushPort,
                recipientUserId,
                type,
                title,
                body,
                targetType,
                targetId,
                ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning(
                "Payment notification '{0}' for target '{1}:{2}' failed: {3}",
                type, targetType, targetId, ex.GetType().Name);
        }
    }

    private static async Task SendPushCoreAsync(
        IDeviceRegistrationRepository deviceRepo,
        IPushNotificationPort pushPort,
        string recipientUserId,
        NotificationType type,
        string title,
        string body,
        NotificationTargetType? targetType,
        string? targetId,
        CancellationToken ct)
    {
        var registrations = await deviceRepo.ListByUserIdAsync(recipientUserId, ct).ConfigureAwait(false);
        var tokens = registrations
            .Select(registration => registration.PushToken)
            .Where(token => !string.IsNullOrWhiteSpace(token))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (tokens.Count == 0)
        {
            return;
        }

        var result = await pushPort.SendAsync(
            tokens,
            new PushMessage(title, body, type, targetType, targetId),
            ct).ConfigureAwait(false);

        if (result.InvalidTokens.Count > 0)
        {
            await deviceRepo.DeleteByPushTokensAsync(result.InvalidTokens, ct).ConfigureAwait(false);
        }
    }
}
