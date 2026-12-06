using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Application.Ports.Outbound;

/// <summary>
/// Outbound port for persisting user push notification device registrations (US07 / T07.2).
/// </summary>
public interface IPushDeviceRepository
{
    Task<IReadOnlyList<PushDeviceRegistration>> GetByUserIdAsync(
        Guid userId,
        bool activeOnly = true,
        CancellationToken cancellationToken = default);

    Task<PushDeviceRegistration?> GetByTokenAsync(
        Guid userId,
        string token,
        CancellationToken cancellationToken = default);

    Task<PushDeviceRegistration> UpsertAsync(
        PushDeviceRegistration registration,
        CancellationToken cancellationToken = default);

    Task<bool> DeactivateByTokenAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}
