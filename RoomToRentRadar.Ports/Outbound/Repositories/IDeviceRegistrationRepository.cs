using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>Persistence port for push device registrations (<c>docs/erd.md</c> §4.12, BR-ALR-06).</summary>
public interface IDeviceRegistrationRepository
{
    Task UpsertAsync(DeviceRegistration registration, CancellationToken ct = default);

    Task DeleteOwnedAsync(Guid installationId, string userId, CancellationToken ct = default);

    Task<IReadOnlyList<DeviceRegistration>> ListByUserIdAsync(string userId, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, IReadOnlyList<DeviceRegistration>>> ListByUserIdsAsync(
        IReadOnlyCollection<string> userIds,
        CancellationToken ct = default);

    Task DeleteByPushTokensAsync(IReadOnlyCollection<string> pushTokens, CancellationToken ct = default);
}
