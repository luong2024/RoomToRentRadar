using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

public interface IUpdateSavedSearchUseCase
{
    Task<SavedSearchDto> ExecuteAsync(string userId, string savedSearchId, UpdateSavedSearchRequest request, CancellationToken ct = default);
}
