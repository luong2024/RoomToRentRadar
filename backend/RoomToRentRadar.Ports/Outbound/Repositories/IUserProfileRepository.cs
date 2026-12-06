using RoomToRentRadar.Domain.Entities;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public interface IUserProfileRepository
{
    Task<UserProfile?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    void Add(UserProfile profile);
}
