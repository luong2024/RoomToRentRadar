using System.Collections.Concurrent;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Notifications;

public interface IPushNotificationSender
{
    Task SendAsync(PushNotificationDto notification, CancellationToken cancellationToken = default);
}

public sealed class InMemoryPushNotificationSender(
    ILogger<InMemoryPushNotificationSender> logger) : IPushNotificationSender
{
    private readonly ConcurrentQueue<PushNotificationDto> _dispatched = new();

    public IReadOnlyCollection<PushNotificationDto> Dispatched => _dispatched.ToArray();

    public Task SendAsync(PushNotificationDto notification, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dispatched.Enqueue(notification);

        logger.LogInformation(
            "Push alert dispatched to user {UserId} for listing {ListingId} (saved search {SavedSearchId})",
            notification.UserId,
            notification.ListingId,
            notification.SavedSearchId);

        return Task.CompletedTask;
    }
}
