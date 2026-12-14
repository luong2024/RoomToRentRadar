using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Persistence port for temporary pending Local registrations awaiting OTP confirmation (BR-AUTH-09, T13.10 Rev 2).
/// </summary>
public interface IPendingEmailRegistrationRepository
{
    Task AddAsync(PendingEmailRegistration pending, CancellationToken ct = default);
    Task<PendingEmailRegistration?> GetLatestByEmailAsync(string normalizedEmail, CancellationToken ct = default);
    Task<PendingEmailRegistration?> GetLatestActiveByEmailAsync(string normalizedEmail, CancellationToken ct = default);
    Task UpdateAsync(PendingEmailRegistration pending, CancellationToken ct = default);
    Task RevokeActiveByEmailAsync(string normalizedEmail, DateTime revokedAtUtc, CancellationToken ct = default);
}
