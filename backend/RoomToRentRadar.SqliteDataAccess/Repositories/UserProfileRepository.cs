using Microsoft.EntityFrameworkCore;
using RoomToRentRadar.Domain.Entities;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.SqliteDataAccess.Repositories;

public sealed class UserProfileRepository(AppDbContext dbContext) : IUserProfileRepository
{
    public Task<UserProfile?> FindByUserIdAsync(Guid userId, CancellationToken cancellationToken)
        => dbContext.UserProfiles.FirstOrDefaultAsync(
            profile => profile.UserId == userId,
            cancellationToken);

    public void Add(UserProfile profile) => dbContext.UserProfiles.Add(profile);
}
