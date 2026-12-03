using RoomToRentRadar.Domain.Aggregates;

namespace RoomToRentRadar.Ports.Outbound.Repositories;

public sealed record RecipientNotificationPreference(string UserId, string PreferredLanguage);

/// <summary>Read-side query port for background alert matching (ISP, BR-ALR-02..03, BR-I18N-04).</summary>
public interface IAlertMatchingQueryRepository
{
    Task<IReadOnlyList<SavedSearch>> ListActiveSavedSearchesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListRecentlyPublishedRoomIdsAsync(DateTime publishedSinceUtc, CancellationToken ct = default);

    Task<IReadOnlyDictionary<string, RecipientNotificationPreference>> GetRecipientPreferencesAsync(
        IReadOnlyCollection<string> userIds,
        CancellationToken ct = default);
}
