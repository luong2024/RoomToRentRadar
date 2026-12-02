using RoomToRentRadar.Ports.Contracts.Requests.SavedSearches;
using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

public interface ICreateSavedSearchUseCase
{
    Task<SavedSearchDto> ExecuteAsync(string userId, CreateSavedSearchRequest request, CancellationToken ct = default);
}
