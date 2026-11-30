using CommunityToolkit.Mvvm.ComponentModel;

namespace RoomToRentRadar.Features.RoomListings.Models;

/// <summary>
/// Supported sorting options for room listings.
/// </summary>
public enum RoomSortOption
{
    Newest,
    PriceAsc,
    PriceDesc,
    DistanceAsc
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
/// Single source of truth for mapping <see cref="RoomSortOption"/> metadata and ordering behavior.
/// </summary>
public static class RoomSortOptionExtensions
{
    public static string ToApiQueryValue(this RoomSortOption sortBy) =>
        sortBy switch
        {
            RoomSortOption.PriceAsc => "price_asc",
            RoomSortOption.PriceDesc => "price_desc",
            RoomSortOption.DistanceAsc => "distance_asc",
            _ => "newest"
        };

    public static IOrderedEnumerable<RoomListItemModel> ApplySort(
        this IEnumerable<RoomListItemModel> source,
        RoomSortOption sortBy) =>
        sortBy switch
        {
            RoomSortOption.PriceAsc => source.OrderBy(r => r.Price).ThenBy(r => r.Id),
            RoomSortOption.PriceDesc => source.OrderByDescending(r => r.Price).ThenBy(r => r.Id),
            RoomSortOption.DistanceAsc => source.OrderBy(r => r.DistanceToCampusKm).ThenBy(r => r.Id),
            _ => source.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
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

    public string DisplayName { get; }

    public RoomSortCategory Category { get; }

    public string ApiQueryValue { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public static IReadOnlyList<RoomSortOptionItem> CreateDefaults() =>
    [
        new(RoomSortOption.Newest, "Mới nhất", RoomSortCategory.Primary, isSelected: true),
        new(RoomSortOption.PriceAsc, "Giá: Thấp đến Cao", RoomSortCategory.Price),
        new(RoomSortOption.PriceDesc, "Giá: Cao đến Thấp", RoomSortCategory.Price),
        new(RoomSortOption.DistanceAsc, "Gần ICTU", RoomSortCategory.Primary)
    ];
}
