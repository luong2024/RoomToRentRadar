using RoomToRentRadar.Shared.Notifications;

namespace RoomToRentRadar.Services.Api;

public interface INotificationsApiClient
{
    Task<IReadOnlyList<NotificationDto>> GetNotificationsAsync(
        int limit = 20,
        CancellationToken cancellationToken = default);
}
