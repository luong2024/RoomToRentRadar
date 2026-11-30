using CommunityToolkit.Mvvm.Input;
using RoomToRentRadar.Services.Maps.Core;

namespace RoomToRentRadar.PageModels;

// UC-06 A5 (US05 AC1): the points of a drawn area can be dragged instead of being drawn again. While
// drawing the area changes at once. A searched area is reshaped as a copy: its results stay as they are
// until the user taps Done, and Cancel brings it back without a new search.
public partial class MapPageModel
{
    // The searched area as it was before the edit.
    private MapDrawing _areaBeforeEdit = MapDrawing.Empty;
    // The filters changed during the edit, so the kept results have to be searched again.
    private bool _staleAfterEdit;

    // An open card, sheet or list is dealt with first.
    private bool CanDragPoints => !IsGuest && !IsDirecting &&
        (IsShapingArea || (Mode == MapMode.Area && Panel == MapPanel.None));

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task MovePointAsync(MapPointMove move)
    {
        if (!CanDragPoints)
        {
            return Task.CompletedTask;
        }

        var searched = Mode == MapMode.Area;
        var drawing = searched ? _drawing.StartEditing() : _drawing;
        var moved = drawing.Move(move.Index, move.Position);
        if (ReferenceEquals(moved, drawing))
        {
            return Task.CompletedTask;
        }

        if (searched)
        {
            _areaBeforeEdit = _drawing;
            _staleAfterEdit = false;
        }

        _drawing = moved;
        if (searched)
        {
            Mode = MapMode.Editing;
        }

        return RefreshDrawingAsync();
    }

    /// <summary>Done: searches the reshaped area.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task FinishEditingAsync()
    {
        if (!IsEditing)
        {
            return Task.CompletedTask;
        }

        var shaped = _drawing.Close();
        if (!shaped.IsClosed)
        {
            return Task.CompletedTask;
        }

        if (shaped.Points.SequenceEqual(_areaBeforeEdit.Points))
        {
            return LeaveEditingAsync();
        }

        ForgetEdit();
        _drawing = shaped;
        return SearchDrawingAsync();
    }

    /// <summary>Cancel or Back: the area and its results are as before.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CancelEditingAsync() => IsEditing ? LeaveEditingAsync() : Task.CompletedTask;

    private Task LeaveEditingAsync()
    {
        var searchAgain = _staleAfterEdit;
        CancelLiveCount();
        _drawing = _areaBeforeEdit;
        ForgetEdit();
        Mode = MapMode.Area;
        Scene = Scene with
        {
            AreaPoints = _drawing.Points, IsAreaClosed = true, ShowAreaPoints = false, IsAreaInvalid = false
        };
        UpdateTexts();
        return searchAgain ? SearchAsync(_drawing.Points) : Task.CompletedTask;
    }

    // Also forgets the broken rule, whose message would otherwise return with the next language change.
    private void ForgetEdit()
    {
        _areaBeforeEdit = MapDrawing.Empty;
        _staleAfterEdit = false;
        ShowDrawingIssue(null);
    }

    partial void OnModeChanged(MapMode value) => SyncAreaInteraction();

    partial void OnPanelChanged(MapPanel value) => SyncAreaInteraction();

    partial void OnIsGuestChanged(bool value) => SyncAreaInteraction();

    // The map must know whether a touch on a point drags it, and whether the pins make way.
    private void SyncAreaInteraction() =>
        Scene = Scene with { CanDragPoints = CanDragPoints, IsEditingArea = IsEditing };
}
