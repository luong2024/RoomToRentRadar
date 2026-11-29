namespace RoomToRentRadar.Ports.Inbound.UseCases.SavedSearches;

public interface IDeleteSavedSearchUseCase
{
    Task ExecuteAsync(string userId, string savedSearchId, CancellationToken ct = default);
}
