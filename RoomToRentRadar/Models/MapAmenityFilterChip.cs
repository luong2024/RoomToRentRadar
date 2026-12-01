using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Models;

public sealed partial class MapAmenityFilterChip : ObservableObject
{
    public MapAmenityFilterChip(AmenityCategory category)
    {
        Category = category;
        Label = AmenityCategoryLabels.Get(category);
    }

    public AmenityCategory Category { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;
}
