using RoomToRentRadar.Api.Models;

namespace RoomToRentRadar.Api.Repositories;

public interface IUserAccountRepository
{
    Task<UserAccountDocument?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<UserAccountDocument?> GetByIdAsync(string userId, CancellationToken cancellationToken = default);
    Task<bool> TryAddAsync(UserAccountDocument user, CancellationToken cancellationToken = default);
}
