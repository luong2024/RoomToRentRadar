using System.Collections.Concurrent;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.Notifications;

public interface IPushNotificationStore
{
    Task RecordSentAsync(PushNotificationDto notification, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PushNotificationDto>> GetByUserAsync(
        string userId,
        CancellationToken cancellationToken = default);
}

public sealed class InMemoryPushNotificationStore : IPushNotificationStore
{
    private readonly ConcurrentDictionary<string, List<PushNotificationDto>> _byUser = new(StringComparer.OrdinalIgnoreCase);

    public Task RecordSentAsync(PushNotificationDto notification, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var list = _byUser.GetOrAdd(notification.UserId, static _ => []);
        lock (list)
        {
            list.Add(notification);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<PushNotificationDto>> GetByUserAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(userId) || !_byUser.TryGetValue(userId.Trim(), out var list))
        {
            return Task.FromResult<IReadOnlyList<PushNotificationDto>>([]);
        }

        lock (list)
        {
            var ordered = list
                .OrderByDescending(x => x.SentAt)
                .ToList();
            return Task.FromResult<IReadOnlyList<PushNotificationDto>>(ordered);
        }
    }
}
