using RoomToRentRadar.Infrastructure.Api;
using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

public sealed class SavedSearchAlertsClient : ISavedSearchAlertsClient
{
    private const string BaseEndpoint = "api/v1/saved-searches";

    private readonly IApiClient _apiClient;
    private readonly IPatchApiClient _patchApiClient;
    private readonly IDeleteApiClient _deleteApiClient;

    public SavedSearchAlertsClient(
        IApiClient apiClient,
        IPatchApiClient patchApiClient,
        IDeleteApiClient deleteApiClient)
    {
        _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
        _patchApiClient = patchApiClient ?? throw new ArgumentNullException(nameof(patchApiClient));
        _deleteApiClient = deleteApiClient ?? throw new ArgumentNullException(nameof(deleteApiClient));
    }

    public async Task<IReadOnlyList<SavedSearchModel>> GetMySavedSearchesAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await _apiClient.GetAsync<SavedSearchListResultModel>(BaseEndpoint, cancellationToken);
        return result?.Items ?? Array.Empty<SavedSearchModel>();
    }

    public async Task<SavedSearchModel> UpdateAlertRuleAsync(
        Guid savedSearchId,
        SavedSearchAlertStatusModel? status = null,
        int? dailyLimit = null,
        CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty)
        {
            throw new ArgumentException("SavedSearchId cannot be empty.", nameof(savedSearchId));
        }

        var request = new UpdateSavedSearchAlertRuleRequestModel(status, dailyLimit);
        var updated = await _patchApiClient.PatchAsync<UpdateSavedSearchAlertRuleRequestModel, SavedSearchModel>(
            $"{BaseEndpoint}/{savedSearchId:D}/alert-rule",
            request,
            cancellationToken);

        return updated ?? throw new InvalidOperationException("The server returned an empty saved search alert response.");
    }

    public Task DeleteSavedSearchAsync(Guid savedSearchId, CancellationToken cancellationToken = default)
    {
        if (savedSearchId == Guid.Empty)
        {
            throw new ArgumentException("SavedSearchId cannot be empty.", nameof(savedSearchId));
        }

        return _deleteApiClient.DeleteAsync($"{BaseEndpoint}/{savedSearchId:D}", cancellationToken);
    }
}
