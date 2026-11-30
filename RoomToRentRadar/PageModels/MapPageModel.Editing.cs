using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

// UC-06 A5 (US05 AC1): the points of a drawn area can be dragged instead of being drawn again.
public partial class MapPageModel
{
    private bool CanDragPoints => !IsGuest && !IsDirecting && Mode == MapMode.Drawing;

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MovePointAsync(MapPointMove move)
    {
        if (!CanDragPoints)
        {
            return Task.CompletedTask;
        }

        var moved = _drawing.Move(move.Index, move.Position);
        if (ReferenceEquals(moved, _drawing))
        {
            return Task.CompletedTask;
        }

        _drawing = moved;
        return RefreshDrawingAsync();
    }

    partial void OnModeChanged(MapMode value) => SyncAreaInteraction();

    // The map must know whether a touch on a point of the area drags it.
    private void SyncAreaInteraction() => Scene = Scene with { CanDragPoints = CanDragPoints };
}
