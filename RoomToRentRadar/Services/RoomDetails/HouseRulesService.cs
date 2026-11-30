using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.RoomDetails;

namespace RoomToRentRadar.Services.RoomDetails;

/// <summary>
/// Fetches and updates versioned house rules for a rental room via the backend API.
/// </summary>
public sealed class HouseRulesService : IHouseRulesService
{
    private readonly IApiClient _apiClient;

    public HouseRulesService(IApiClient apiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
    }

    public async Task<RoomHouseRulesModel?> GetHouseRulesAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules";
        var dto = await _apiClient.GetAsync<RoomHouseRulesApiDto>(endpoint, cancellationToken);
        return dto?.ToModel();
    }

    public async Task<List<HouseRulesVersionModel>> GetHouseRulesHistoryAsync(string roomId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return [];
        }

        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules/versions";
        var dtos = await _apiClient.GetAsync<List<HouseRulesVersionApiDto>>(endpoint, cancellationToken);
        return (dtos ?? []).Select(dto => dto.ToModel()).ToList();
    }

    public async Task<RoomHouseRulesModel?> UpdateHouseRulesAsync(
        string roomId,
        UpdateHouseRulesApiRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(roomId))
        {
            return null;
        }

        ArgumentNullException.ThrowIfNull(request);
        var endpoint = $"api/v1/rooms/{Uri.EscapeDataString(roomId.Trim())}/house-rules";
        var dto = await _apiClient.PutAsync<UpdateHouseRulesApiRequest, RoomHouseRulesApiDto>(endpoint, request, cancellationToken);
        return dto?.ToModel();
    }
}
