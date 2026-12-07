using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Segregated client contract (ISP) for managing saved search alert rules and deleting saved searches.
/// </summary>
public interface ISavedSearchAlertsClient
{
    Task<IReadOnlyList<SavedSearchModel>> GetMySavedSearchesAsync(CancellationToken cancellationToken = default);

    Task<SavedSearchModel> UpdateAlertRuleAsync(
        Guid savedSearchId,
        SavedSearchAlertStatusModel? status = null,
        int? dailyLimit = null,
        CancellationToken cancellationToken = default);

    Task DeleteSavedSearchAsync(Guid savedSearchId, CancellationToken cancellationToken = default);
}
