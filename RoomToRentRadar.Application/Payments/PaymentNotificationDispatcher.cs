using System.Diagnostics;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Outbound.ExternalServices;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.Payments;

internal static class PaymentNotificationDispatcher
{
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
