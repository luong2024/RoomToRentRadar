using RoomToRentRadar.Models.Contracts;

namespace RoomToRentRadar.Services;

public sealed class HouseRulesService(IHouseRulesApiService api, IAuthSessionService session) : IHouseRulesService
{
    public async Task<HouseRulesUpdateResult> UpdateHouseRulesAsync(
        string listingId, UpdateHouseRulesRequestContract request,
        HouseRulesResponseContract? currentState = null, CancellationToken cancellationToken = default)
    {
        if (session.UserRole != "Landlord") throw new UnauthorizedAccessException("Cần đăng nhập bằng tài khoản chủ trọ.");
        var response = await api.UpdateHouseRulesAsync(listingId, request, cancellationToken: cancellationToken);
        return new HouseRulesUpdateResult(response, IsFromLiveApi: true);
    }
}
