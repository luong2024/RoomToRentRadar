using RoomToRentRadar.Shared.Auth;
using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.Services.Api;

public interface IProfileClient
{
    Task<UserProfileDto> GetProfileAsync(CancellationToken cancellationToken = default);

    Task<UserProfileDto> UpdateDisplayNameAsync(
        string displayName,
        CancellationToken cancellationToken = default);

    Task<UserProfileDto> UpdateProfileDetailsAsync(
        UpdateUserProfileDetailsRequest request,
        CancellationToken cancellationToken = default);
}
