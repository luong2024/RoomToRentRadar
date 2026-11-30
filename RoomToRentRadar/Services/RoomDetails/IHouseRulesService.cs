using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

public interface IHouseRulesService
{
    Task<RoomHouseRulesModel?> GetHouseRulesAsync(string roomId, CancellationToken cancellationToken = default);
    Task<List<HouseRulesVersionModel>> GetHouseRulesHistoryAsync(string roomId, CancellationToken cancellationToken = default);
    Task<RoomHouseRulesModel?> UpdateHouseRulesAsync(string roomId, UpdateHouseRulesApiRequest request, CancellationToken cancellationToken = default);
}
