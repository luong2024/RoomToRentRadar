using RoomToRentRadar.Shared.Dtos;

namespace RoomToRentRadar.Api.Services.HouseRules;

public interface IHouseRulesService
{
    Task<HouseRulesResponseDto> GetByListingIdAsync(
        string listingId,
        CancellationToken cancellationToken = default);

    Task<HouseRulesResponseDto> UpdateHouseRulesAsync(
        string listingId,
        string landlordId,
        UpdateHouseRulesRequestDto request,
        CancellationToken cancellationToken = default);
}
