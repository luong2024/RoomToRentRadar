using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

public interface ISetSavedSearchAlertUseCase
{
    Task<SavedSearchDto> ExecuteAsync(string userId, string savedSearchId, SetAlertStateRequest request, CancellationToken ct = default);
}
