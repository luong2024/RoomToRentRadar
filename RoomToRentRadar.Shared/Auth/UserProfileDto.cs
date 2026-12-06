using RoomToRentRadar.Shared.Profile;

namespace RoomToRentRadar.Shared.Auth;

public sealed record UserProfileDto(
    Guid UserId,
    string Email,
    string DisplayName,
    string Role,
    DateTime CreatedAt,
    UserProfileDetailsDto? Details = null,
    LandlordProfileStatsDto? LandlordStats = null);
