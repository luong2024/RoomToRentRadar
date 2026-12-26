using RoomToRentRadar.Models.Notifications;

namespace RoomToRentRadar.Services.Notifications;

/// <summary>
/// Formats a <see cref="SavedSearchCriteriaModel"/> into a concise, human-readable summary string (SRP).
/// </summary>
public interface ISavedSearchCriteriaSummaryFormatter
{
    string Format(SavedSearchCriteriaModel? criteria);
}
