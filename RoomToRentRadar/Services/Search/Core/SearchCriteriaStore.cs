using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;

namespace RoomToRentRadar.Services.Search.Core;

public sealed class SearchCriteriaStore : ISearchCriteriaStore
{
    private readonly object _gate = new();
    private RoomSearchCriteria _current = RoomSearchCriteria.Default;
    private (string? CampusId, string CampusDisplayName)? _rememberedCampus;

    public RoomSearchCriteria Current
    {
        get
        {
            lock (_gate)
                return _current;
        }
    }

    public event EventHandler<RoomSearchCriteria>? CriteriaChanged;

    public void Apply(RoomSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        lock (_gate)
        {
            if (_current.IsEquivalentTo(criteria))
                return;

            _current = criteria;
        }

        CriteriaChanged?.Invoke(this, criteria);
    }

    // BR-CMP-04: clearing filters resets to the selected campus from SetCampus rather than a saved search's campus.
    public RoomSearchCriteria CreateClearedCriteria()
    {
        lock (_gate)
        {
            var cleared = _current.ClearFiltersPreservingCampus();
            return _rememberedCampus is { } campus
                ? cleared with { CampusId = campus.CampusId, CampusDisplayName = campus.CampusDisplayName }
                : cleared;
        }
    }

    public void ClearFilters() => Apply(CreateClearedCriteria());

    public void RemoveChip(ActiveFilterChipKind kind, RoomType? roomType = null) =>
        Apply(Current.RemoveChip(kind, roomType));

    public void SetSort(string? sort)
    {
        var normalized =
            string.IsNullOrWhiteSpace(sort) ||
            string.Equals(sort, RoomSearchRequest.DefaultSort, StringComparison.Ordinal)
                ? null
                : sort;

        Apply(Current with { Sort = normalized });
    }

    public void SetCampus(string? campusId, string campusDisplayName)
    {
        RoomSearchCriteria updated;
        lock (_gate)
        {
            _rememberedCampus = (campusId, campusDisplayName);
            updated = _current with { CampusId = campusId, CampusDisplayName = campusDisplayName };
            if (_current.IsEquivalentTo(updated))
                return;

            _current = updated;
        }

        CriteriaChanged?.Invoke(this, updated);
    }
}
