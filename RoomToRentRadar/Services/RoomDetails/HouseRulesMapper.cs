using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

internal static class HouseRulesMapper
{
    internal static RoomHouseRulesModel ToModel(this RoomHouseRulesApiDto dto) =>
        new()
        {
            RoomId = dto.RoomId,
            LandlordId = dto.LandlordId,
            Version = dto.Version,
            QuietHours = dto.QuietHours,
            GuestPolicy = dto.GuestPolicy,
            CookingRules = dto.CookingRules,
            ParkingRules = dto.ParkingRules,
            AdditionalRules = dto.AdditionalRules ?? [],
            UpdatedAtUtc = dto.UpdatedAtUtc,
            UpdatedByUserId = dto.UpdatedByUserId,
            IsLegacyFallback = dto.IsLegacyFallback
        };

    internal static HouseRulesVersionModel ToModel(this HouseRulesVersionApiDto dto) =>
        new()
        {
            RoomId = dto.RoomId,
            Version = dto.Version,
            QuietHours = dto.QuietHours,
            GuestPolicy = dto.GuestPolicy,
            CookingRules = dto.CookingRules,
            ParkingRules = dto.ParkingRules,
            AdditionalRules = dto.AdditionalRules ?? [],
            ChangeNote = dto.ChangeNote,
            UpdatedAtUtc = dto.UpdatedAtUtc,
            UpdatedByUserId = dto.UpdatedByUserId
        };
}
