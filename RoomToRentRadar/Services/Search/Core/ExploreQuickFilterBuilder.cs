using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Domain.Enums;
using RoomToRentRadar.Resources.Strings;

namespace RoomToRentRadar.Services.Search.Core;

public enum ExploreQuickFilterKind
{
    Under1_5M,
    Under2_5M,
    Within1Km,
    BoardingRoom,
    MiniApartment,
    Newest
}

public sealed class ExploreQuickFilterItem : ObservableObject
{
    private string _label;
    private string _accessibilityLabel;
    private bool _isSelected;

    public ExploreQuickFilterItem(
        ExploreQuickFilterKind kind,
        string label,
        string accessibilityLabel,
        bool isSelected)
    {
        Kind = kind;
        _label = label;
        _accessibilityLabel = accessibilityLabel;
        _isSelected = isSelected;
    }

    public ExploreQuickFilterKind Kind { get; }

    public string Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public string AccessibilityLabel
    {
        get => _accessibilityLabel;
        private set => SetProperty(ref _accessibilityLabel, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        private set => SetProperty(ref _isSelected, value);
    }

    public void Apply(string label, string accessibilityLabel, bool isSelected)
    {
        Label = label;
        AccessibilityLabel = accessibilityLabel;
        IsSelected = isSelected;
    }
}

public static class ExploreQuickFilterBuilder
{
    private const long Under1_5MVnd = 1_500_000;
    private const long Under2_5MVnd = 2_500_000;
    private const double Within1KmDistance = 1.0;
    private const string NewestSortValue = "newest";

    private static readonly (ExploreQuickFilterKind Kind, string ResourceKey)[] Presets =
    [
        (ExploreQuickFilterKind.Under1_5M, "Explore_QuickFilter_Under1_5M"),
        (ExploreQuickFilterKind.Under2_5M, "Explore_QuickFilter_Under2_5M"),
        (ExploreQuickFilterKind.Within1Km, "Explore_QuickFilter_Within1Km"),
        (ExploreQuickFilterKind.BoardingRoom, "Explore_QuickFilter_BoardingRoom"),
        (ExploreQuickFilterKind.MiniApartment, "Explore_QuickFilter_MiniApartment"),
        (ExploreQuickFilterKind.Newest, "Explore_QuickFilter_Newest")
    ];

    public static IReadOnlyList<ExploreQuickFilterItem> Build(RoomSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        var items = new List<ExploreQuickFilterItem>(Presets.Length);
        var hintTemplate = AppResources.GetString("Explore_QuickFilter_ToggleHint");

        foreach (var (kind, resourceKey) in Presets)
        {
            var label = AppResources.GetString(resourceKey);
            var accessibilityLabel = string.Format(CultureInfo.CurrentCulture, hintTemplate, label);
            items.Add(new ExploreQuickFilterItem(kind, label, accessibilityLabel, IsSelected(criteria, kind)));
        }

        return items;
    }

    public static void Sync(IList<ExploreQuickFilterItem> target, RoomSearchCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(criteria);

        var hintTemplate = AppResources.GetString("Explore_QuickFilter_ToggleHint");

        if (HasMatchingPresetOrder(target))
        {
            for (var i = 0; i < Presets.Length; i++)
            {
                var (kind, resourceKey) = Presets[i];
                var label = AppResources.GetString(resourceKey);
                var accessibilityLabel = string.Format(CultureInfo.CurrentCulture, hintTemplate, label);
                target[i].Apply(label, accessibilityLabel, IsSelected(criteria, kind));
            }

            return;
        }

        target.Clear();
        foreach (var item in Build(criteria))
        {
            target.Add(item);
        }
    }

    private static bool HasMatchingPresetOrder(IList<ExploreQuickFilterItem> target)
    {
        if (target.Count != Presets.Length)
        {
            return false;
        }

        for (var i = 0; i < Presets.Length; i++)
        {
            if (target[i].Kind != Presets[i].Kind)
            {
                return false;
            }
        }

        return true;
    }

    public static RoomSearchCriteria Toggle(RoomSearchCriteria criteria, ExploreQuickFilterKind kind)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        return kind switch
        {
            ExploreQuickFilterKind.Under1_5M => ToggleMaxRent(criteria, Under1_5MVnd),
            ExploreQuickFilterKind.Under2_5M => ToggleMaxRent(criteria, Under2_5MVnd),
            ExploreQuickFilterKind.Within1Km => ToggleMaxDistance(criteria, Within1KmDistance),
            ExploreQuickFilterKind.BoardingRoom => ToggleRoomType(criteria, RoomType.BoardingRoom),
            ExploreQuickFilterKind.MiniApartment => ToggleRoomType(criteria, RoomType.MiniApartment),
            ExploreQuickFilterKind.Newest => ToggleNewestSort(criteria),
            _ => criteria
        };
    }

    private static bool IsSelected(RoomSearchCriteria criteria, ExploreQuickFilterKind kind) => kind switch
    {
        ExploreQuickFilterKind.Under1_5M => criteria.MinRentVnd is null && criteria.MaxRentVnd == Under1_5MVnd,
        ExploreQuickFilterKind.Under2_5M => criteria.MinRentVnd is null && criteria.MaxRentVnd == Under2_5MVnd,
        ExploreQuickFilterKind.Within1Km => criteria.MaxDistanceKm.HasValue && Math.Abs(criteria.MaxDistanceKm.Value - Within1KmDistance) < 0.001,
        ExploreQuickFilterKind.BoardingRoom => criteria.RoomTypes.Contains(RoomType.BoardingRoom),
        ExploreQuickFilterKind.MiniApartment => criteria.RoomTypes.Contains(RoomType.MiniApartment),
        ExploreQuickFilterKind.Newest => string.Equals(criteria.Sort, NewestSortValue, StringComparison.Ordinal),
        _ => false
    };

    private static RoomSearchCriteria ToggleMaxRent(RoomSearchCriteria criteria, long maxRentVnd)
    {
        var isAlreadyActive = criteria.MinRentVnd is null && criteria.MaxRentVnd == maxRentVnd;
        return isAlreadyActive
            ? criteria with { MaxRentVnd = null }
            : criteria with { MinRentVnd = null, MaxRentVnd = maxRentVnd };
    }

    private static RoomSearchCriteria ToggleMaxDistance(RoomSearchCriteria criteria, double maxDistanceKm)
    {
        var isAlreadyActive = criteria.MaxDistanceKm.HasValue && Math.Abs(criteria.MaxDistanceKm.Value - maxDistanceKm) < 0.001;
        return criteria with { MaxDistanceKm = isAlreadyActive ? null : maxDistanceKm };
    }

    private static RoomSearchCriteria ToggleRoomType(RoomSearchCriteria criteria, RoomType roomType)
    {
        var updated = criteria.RoomTypes.Contains(roomType)
            ? criteria.RoomTypes.Where(t => t != roomType).ToArray()
            : criteria.RoomTypes.Append(roomType).ToArray();

        return criteria with { RoomTypes = updated };
    }

    private static RoomSearchCriteria ToggleNewestSort(RoomSearchCriteria criteria)
    {
        var isAlreadyActive = string.Equals(criteria.Sort, NewestSortValue, StringComparison.Ordinal);
        return criteria with { Sort = isAlreadyActive ? null : NewestSortValue };
    }
}
