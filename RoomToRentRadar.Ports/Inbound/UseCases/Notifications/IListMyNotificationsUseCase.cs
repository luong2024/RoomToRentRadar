using RoomToRentRadar.Ports.Contracts.Responses.Notifications;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Notifications;

/// <summary>Returns the current user's notification inbox newest first (<c>listMyNotifications</c>, US07).</summary>
public interface IListMyNotificationsUseCase
{
    Task<PagedNotifications> ExecuteAsync(string userId, int pageNumber, int pageSize, CancellationToken ct = default);
}
