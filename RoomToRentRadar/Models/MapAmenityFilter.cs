using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Shared.Nearby;

namespace RoomToRentRadar.Models;

public sealed partial class MapAmenityFilter : ObservableObject
{
    private readonly Action<MapAmenityFilter> _toggle;

    public MapAmenityFilter(
        AmenityCategory category,
        string label,
        Color dotColor,
        Action<MapAmenityFilter> toggle)
    {
        Category = category;
        Label = label;
        DotColor = dotColor;
        _toggle = toggle;
        ToggleCommand = new RelayCommand(() => _toggle(this));
    }

    public AmenityCategory Category { get; }

    public string Label { get; }

    public Color DotColor { get; }

    public IRelayCommand ToggleCommand { get; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;
}
