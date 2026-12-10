using RoomToRentRadar.Domain.Exceptions;
using RoomToRentRadar.Ports.Outbound.Repositories;

namespace RoomToRentRadar.Application.UseCases.Landlord;

/// <summary>
/// BR-AUTH-03 / C19: reloads the caller from the database before any publish, so a still-valid JWT
/// cannot bypass an Admin lock, unverification or role change performed in the last 30 minutes.
/// </summary>
internal static class LandlordPublishGuard
{
    public static async Task EnsureVerifiedPublisherAsync(
        string landlordId,
        IUserRepository userRepository,
        DateTime utcNow,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(userRepository);

        var user = await userRepository.GetByIdAsync(landlordId, ct).ConfigureAwait(false);
        if (user is null)
        {
            throw new ForbiddenRoleException(
                "The authenticated account does not exist or is not permitted to publish listings.");
        }

        user.EnsureNotLockedOut(utcNow);
        user.EnsureCanPublishListing();

        // BR-AUTH-03 / C13: the public feed only exposes listings of verified landlords.
        if (!user.IsVerified)
        {
            throw new LandlordNotApprovedException(user.Id);
        }
    }
}
