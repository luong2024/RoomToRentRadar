using RoomToRentRadar.Shared.SavedSearches;

namespace RoomToRentRadar.Services.Api;

public interface ISavedSearchesApiClient
{
    Task<SavedSearchDto> CreateSavedSearchAsync(
        CreateSavedSearchRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>Returns null when the saved search no longer exists on the server.</summary>
    Task<SavedSearchDto?> SetSavedSearchAlertAsync(
        Guid id,
        SavedSearchAlertState alertState,
        CancellationToken cancellationToken = default);

    Task DeleteSavedSearchAsync(Guid id, CancellationToken cancellationToken = default);
}
