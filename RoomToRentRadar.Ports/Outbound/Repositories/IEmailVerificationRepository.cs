using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

/// <summary>
/// Persistence port for hashed email verification OTP records (BR-AUTH-09, T13.10).
/// </summary>
public interface IEmailVerificationRepository
{
    Task AddAsync(EmailVerificationCode code, CancellationToken ct = default);
    Task<EmailVerificationCode?> GetLatestByUserIdAsync(string userId, CancellationToken ct = default);
    Task<EmailVerificationCode?> GetLatestActiveByUserIdAsync(string userId, CancellationToken ct = default);
    Task UpdateAsync(EmailVerificationCode code, CancellationToken ct = default);
    Task RevokeActiveByUserIdAsync(string userId, DateTime revokedAtUtc, CancellationToken ct = default);
}
