using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Helpers;
using RoomToRentRadar.Shared.Amenities;

namespace RoomToRentRadar.Models;

public sealed partial class MapAmenityFilterChip : ObservableObject
{
    public MapAmenityFilterChip(AmenityCategory category)
    {
        Category = category;
        Label = AmenityCategoryLabels.Title(category);
    }

    public AmenityCategory Category { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}
