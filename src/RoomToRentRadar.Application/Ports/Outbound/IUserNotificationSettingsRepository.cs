using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for persisting per-user global notification preferences (US07 / T07.2).
/// </summary>
public interface IUserNotificationSettingsRepository
{
    Task<UserNotificationSettings?> GetByUserIdAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<UserNotificationSettings> UpsertAsync(
        UserNotificationSettings settings,
        CancellationToken cancellationToken = default);
}
