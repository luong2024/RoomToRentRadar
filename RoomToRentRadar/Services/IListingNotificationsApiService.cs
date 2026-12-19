using Refit;
using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Services;

public interface IListingNotificationsApiService
{
    [Get("/api/v1/notifications")]
    Task<IReadOnlyList<PushNotificationDto>> GetAsync(
        [Header("X-User-Id")] string userId,
        CancellationToken cancellationToken = default);
}
