using RoomToRentRadar.Ports.Contracts.Responses.SavedSearches;

namespace RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

public interface IListMySavedSearchesUseCase
{
    Task<IReadOnlyList<SavedSearchDto>> ExecuteAsync(string userId, CancellationToken ct = default);
}
