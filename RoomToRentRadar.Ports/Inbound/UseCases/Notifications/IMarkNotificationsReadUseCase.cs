using RoomToRentRadar.Ports.Contracts.Requests.Notifications;

namespace RoomToRentRadar.Ports.Inbound.UseCases.Notifications;

/// <summary>Marks specified or all notifications of the current user as read (<c>markNotificationsRead</c>).</summary>
public interface IMarkNotificationsReadUseCase
{
    Task ExecuteAsync(string userId, MarkNotificationsReadRequest request, CancellationToken ct = default);
}
