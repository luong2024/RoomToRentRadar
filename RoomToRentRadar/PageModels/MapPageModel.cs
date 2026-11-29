using CommunityToolkit.Mvvm.ComponentModel;
using RoomToRentRadar.Client.Adapters.Abstractions;
using RoomToRentRadar.Domain.ValueObjects;
using RoomToRentRadar.PageModels.Base;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

/// <summary>SCR-MAP-01 / UC-06 (US05).</summary>
public partial class MapPageModel : BasePageModel
{
    private readonly ICampusSelectionService _campusSelection;

    public MapPageModel(ICampusSelectionService campusSelection)
    {
        _campusSelection = campusSelection ?? throw new ArgumentNullException(nameof(campusSelection));
    }

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial MapCamera? Camera { get; set; }

    public async Task InitializeAsync()
    {
        await _campusSelection.GetCampusesAsync();
        var campus = _campusSelection.SelectedCampus;
        if (campus is null)
        {
            return;
        }

        var position = new GeoPoint(campus.Latitude, campus.Longitude);
        Scene = Scene with { Campus = new MapMarker(position, campus.ShortName) };
        Camera = new MapCamera(position, 1500, 1);
    }
}
