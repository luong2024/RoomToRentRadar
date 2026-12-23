using RoomToRentRadar.Application.Ports.Outbound;
using RoomToRentRadar.Domain.Enums;

namespace RoomToRentRadar.Application.UseCases.RentalConfirmations;

public sealed class RentalReviewerResolver(IRentalProviderContactDirectory contacts, IUserReader users)
{
    public async Task<RentalProviderRoute?> ResolveAsync(string roomId, CancellationToken token)
    {
        var route = contacts.FindByRoomId(roomId);
        if (route?.LandlordUserId is not { } reviewer)
            return route;

        return await users.GetByIdAsync(reviewer, token) is { Role: UserRole.Landlord, IsActive: true } &&
            contacts.FindByRoomId(roomId) == route
                ? route : route with { LandlordUserId = null };
    }
}
