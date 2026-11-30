using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Core.Localization;

namespace RoomToRentRadar.Models.RoomListings;

/// <summary>
/// Supported sorting options for room listings.
/// </summary>
public enum RoomSortOption
{
    DistanceAsc,
    PriceAsc,
    PriceDesc,
    Newest
}

/// <summary>
/// Presentation group for a sort option in the listings toolbar.
/// </summary>
public enum RoomSortCategory
{
    Primary,
    Price
}

/// <summary>
/// Single source of truth for mapping <see cref="RoomSortOption"/> metadata, API parameters, and ordering behavior.
/// </summary>
public static class RoomSortOptionExtensions
{
    public static string ToApiQueryValue(this RoomSortOption sortBy) =>
        sortBy switch
        {
            RoomSortOption.PriceAsc => "price_asc",
            RoomSortOption.PriceDesc => "price_desc",
            RoomSortOption.Newest => "newest",
            _ => "distance_asc"
        };

    public static (string SortBy, string SortOrder) ToApiSortParameters(this RoomSortOption sortBy) =>
        sortBy switch
        {
            RoomSortOption.PriceAsc => ("price", "asc"),
            RoomSortOption.PriceDesc => ("price", "desc"),
            RoomSortOption.DistanceAsc => ("distance", "asc"),
            _ => ("distance", "asc")
        };

    public static string? GetLocalizationKey(this RoomSortOption sortBy) =>
        sortBy switch
        {
            RoomSortOption.DistanceAsc => "Sort_DistanceAsc",
            RoomSortOption.PriceAsc => "Sort_PriceAsc",
            RoomSortOption.PriceDesc => "Sort_PriceDesc",
            _ => null
        };

    public static IOrderedEnumerable<RoomListItemModel> ApplySort(
        this IEnumerable<RoomListItemModel> source,
        RoomSortOption sortBy,
        bool defaultToNewest = false) =>
        sortBy switch
        {
            RoomSortOption.PriceAsc => source.OrderBy(r => r.Price).ThenBy(r => r.Id),
            RoomSortOption.PriceDesc => source.OrderByDescending(r => r.Price).ThenBy(r => r.Id),
            RoomSortOption.DistanceAsc => source.OrderBy(r => r.DistanceToCampusKm ?? double.MaxValue).ThenBy(r => r.Id),
            _ => defaultToNewest
                ? source.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
                : source.OrderBy(r => r.DistanceToCampusKm ?? double.MaxValue).ThenBy(r => r.Id)
        };
}

/// <summary>
/// Represents a selectable sort option pill item for UI binding.
/// </summary>
public sealed partial class RoomSortOptionItem : ObservableObject
{
    public RoomSortOptionItem(
        RoomSortOption option,
        string displayName,
        RoomSortCategory category = RoomSortCategory.Primary,
        bool isSelected = false)
    {
        Option = option;
        DisplayName = displayName;
        Category = category;
        ApiQueryValue = option.ToApiQueryValue();
        IsSelected = isSelected;
    }

    public RoomSortOption Option { get; }

    [ObservableProperty]
    public partial string DisplayName { get; set; }

    public RoomSortCategory Category { get; }

    public string ApiQueryValue { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public void UpdateDisplayName()
    {
        var key = Option.GetLocalizationKey();
        if (key is not null)
        {
            DisplayName = LocalizationResourceManager.Instance[key];
        }
    }

    public static IReadOnlyList<RoomSortOptionItem> CreateDefaults() =>
    [
        new(RoomSortOption.DistanceAsc, LocalizationResourceManager.Instance["Sort_DistanceAsc"], RoomSortCategory.Primary, isSelected: true),
        new(RoomSortOption.PriceAsc, LocalizationResourceManager.Instance["Sort_PriceAsc"], RoomSortCategory.Price),
        new(RoomSortOption.PriceDesc, LocalizationResourceManager.Instance["Sort_PriceDesc"], RoomSortCategory.Price)
    ];
}
