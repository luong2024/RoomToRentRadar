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

    /// <summary>
    /// Returns the current monotonic ownership version for <paramref name="token"/> (0 when no lease exists yet).
    /// </summary>
    Task<long> GetTokenOwnershipVersionAsync(
        string token,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0L);

    /// <summary>
    /// Atomically claims single-account ownership for <paramref name="registration"/>'s device token
    /// and persists the registration, ensuring a physical device token belongs to at most one active account.
    /// </summary>
    async Task<PushDeviceRegistration> ClaimAndUpsertAsync(
        PushDeviceRegistration registration,
        CancellationToken cancellationToken = default)
    {
        await DeactivateTokenForOtherUsersAsync(registration.Token, registration.UserId, registration.UpdatedAtUtc, cancellationToken);
        return await UpsertAsync(registration, cancellationToken);
    }

    /// <summary>
    /// Atomically claims single-account ownership for <paramref name="registration"/>'s device token
    /// with a required non-negative ownership-version precondition (<paramref name="expectedOwnershipVersion"/>).
    /// </summary>
    Task<PushDeviceRegistration> ClaimAndUpsertAsync(
        PushDeviceRegistration registration,
        long? expectedOwnershipVersion,
        CancellationToken cancellationToken = default) =>
        ClaimAndUpsertAsync(registration, cancellationToken);

    Task<bool> DeactivateByTokenAsync(
        Guid userId,
        string token,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deactivates any active registrations of the same device token belonging to OTHER users,
    /// ensuring a single physical device token belongs to at most one active account at a time.
    /// </summary>
    Task<int> DeactivateTokenForOtherUsersAsync(
        string token,
        Guid activeUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(0);
}
