using System.Globalization;
using RoomToRentRadar.Domain.Aggregates;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.Ports.Contracts.Requests.Rooms;
using RoomToRentRadar.Ports.Contracts.Responses.Rooms;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Search.Core;

public sealed record SavedSearchDraft(
    SearchCriteriaDto Criteria,
    string CampusDisplayName,
    bool IsAreaSearch);

public sealed record PendingMapAreaDraft(
    string CampusId,
    string CampusDisplayName,
    IReadOnlyList<GeoPointDto> Polygon);

public interface ISavedSearchDraftStore
{
    void SetPendingDraft(SavedSearchDraft draft, bool resumeAfterSignIn = false);

    SavedSearchDraft? ConsumePendingDraft();

    bool ConsumeResumeAfterSignIn();

    void ClearResumeAfterSignIn();

    void SetPendingMapArea(PendingMapAreaDraft area);

    PendingMapAreaDraft? ConsumePendingMapArea();
}

public sealed class SavedSearchDraftStore : ISavedSearchDraftStore
{
    private readonly object _gate = new();
    private SavedSearchDraft? _pendingDraft;
    private bool _resumeAfterSignIn;
    private PendingMapAreaDraft? _pendingMapArea;

    public void SetPendingDraft(SavedSearchDraft draft, bool resumeAfterSignIn = false)
    {
        ArgumentNullException.ThrowIfNull(draft);
        lock (_gate)
        {
            _pendingDraft = draft;
            _resumeAfterSignIn = resumeAfterSignIn;
        }
    }

    public SavedSearchDraft? ConsumePendingDraft()
    {
        lock (_gate)
        {
            var draft = _pendingDraft;
            _pendingDraft = null;
            _resumeAfterSignIn = false;
            return draft;
        }
    }

    public bool ConsumeResumeAfterSignIn()
    {
        lock (_gate)
        {
            var resume = _resumeAfterSignIn;
            _resumeAfterSignIn = false;
            return resume;
        }
    }

    public void ClearResumeAfterSignIn()
    {
        lock (_gate)
        {
            _resumeAfterSignIn = false;
        }
    }

    public void SetPendingMapArea(PendingMapAreaDraft area)
    {
        ArgumentNullException.ThrowIfNull(area);
        lock (_gate)
        {
            _pendingMapArea = area with { Polygon = area.Polygon.ToArray() };
        }
    }

    public PendingMapAreaDraft? ConsumePendingMapArea()
    {
        lock (_gate)
        {
            var area = _pendingMapArea;
            _pendingMapArea = null;
            return area;
        }
    }
}

/// <summary>
/// Pure-C# conversion, summary formatting, and default name generation for saved searches (UC-07, SCR-SAVED-01).
/// </summary>
public static class SavedSearchHelper
{
    private static readonly string[] AreaAllowedSorts = ["distance", "price_asc", "price_desc"];

    public static SearchCriteriaDto ToSearchCriteriaDto(
        RoomSearchCriteria criteria,
        string fallbackCampusId,
        IReadOnlyList<GeoPoint>? polygon = null)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentException.ThrowIfNullOrWhiteSpace(fallbackCampusId);

        var campusId = string.IsNullOrWhiteSpace(criteria.CampusId)
            ? fallbackCampusId
            : criteria.CampusId;

        var polygonDto = polygon is { Count: >= GeoPolygon.MinVertices }
            ? polygon.Select(p => new GeoPointDto(p.Latitude, p.Longitude)).ToArray()
            : null;

        var sort = criteria.EffectiveSort;
        if (polygonDto is not null && !AreaAllowedSorts.Contains(sort, StringComparer.Ordinal))
        {
            sort = RoomSearchRequest.DefaultSort;
        }

        return new SearchCriteriaDto(
            CampusId: campusId,
            MinRentVnd: criteria.MinRentVnd,
            MaxRentVnd: criteria.MaxRentVnd,
            MinAreaM2: criteria.MinAreaM2,
            MaxAreaM2: criteria.MaxAreaM2,
            RoomTypes: criteria.RoomTypes.Count == 0 ? null : criteria.RoomTypes.ToArray(),
            MaxDistanceKm: criteria.MaxDistanceKm,
            Sort: sort,
            Polygon: polygonDto);
    }

    public static RoomSearchCriteria ToRoomSearchCriteria(SearchCriteriaDto dto, string campusDisplayName)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new RoomSearchCriteria
        {
            CampusId = dto.CampusId,
            CampusDisplayName = string.IsNullOrWhiteSpace(campusDisplayName) ? dto.CampusId : campusDisplayName,
            MinRentVnd = dto.MinRentVnd,
            MaxRentVnd = dto.MaxRentVnd,
            MinAreaM2 = dto.MinAreaM2,
            MaxAreaM2 = dto.MaxAreaM2,
            RoomTypes = dto.RoomTypes is { Count: > 0 } ? dto.RoomTypes.ToArray() : Array.Empty<RoomType>(),
            MaxDistanceKm = dto.MaxDistanceKm,
            Sort = string.Equals(dto.Sort, RoomSearchRequest.DefaultSort, StringComparison.Ordinal) ? null : dto.Sort
        };
    }

    /// <summary>Formats e.g. "&lt; 3M · Boarding room · ≤ 2 km · Drawn area" using current culture.</summary>
    public static string BuildSummary(SearchCriteriaDto criteria, string? campusDisplayName = null)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var campusLabel = string.IsNullOrWhiteSpace(campusDisplayName) ? criteria.CampusId : campusDisplayName.Trim();
        var searchCriteria = ToRoomSearchCriteria(criteria, campusLabel);
        var parts = ActiveFilterChipBuilder.Build(searchCriteria)
            .Select(chip => chip.Label)
            .ToList();

        if (criteria.Polygon is { Count: > 0 })
        {
            parts.Add(AppResources.GetString("SavedSearches_Summary_DrawnArea"));
        }

        if (parts.Count == 0)
        {
            parts.Add(string.Format(
                CultureInfo.CurrentCulture,
                AppResources.GetString("SavedSearches_Summary_AllNear"),
                campusLabel));
        }

        return string.Join(" · ", parts);
    }

    /// <summary>Suggests a concise name within the 50-character limit (BR-SRCH-08), e.g. "Near ICTU &lt; 2.5M".</summary>
    public static string SuggestDefaultName(SearchCriteriaDto criteria, string campusDisplayName)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var campus = string.IsNullOrWhiteSpace(campusDisplayName) ? criteria.CampusId : campusDisplayName.Trim();
        var baseName = criteria.Polygon is { Count: > 0 }
            ? string.Format(CultureInfo.CurrentCulture, AppResources.GetString("SavedSearches_DefaultName_Area"), campus)
            : string.Format(CultureInfo.CurrentCulture, AppResources.GetString("SavedSearches_DefaultName_Near"), campus);

        if (criteria.MaxRentVnd.HasValue || criteria.MinRentVnd.HasValue)
        {
            var chips = ActiveFilterChipBuilder.Build(ToRoomSearchCriteria(criteria, campus));
            if (chips.Count > 0)
            {
                baseName = $"{baseName} · {chips[0].Label}";
            }
        }

        return baseName.Length <= SavedSearch.MaxNameLength
            ? baseName
            : baseName[..SavedSearch.MaxNameLength].TrimEnd();
    }
}
