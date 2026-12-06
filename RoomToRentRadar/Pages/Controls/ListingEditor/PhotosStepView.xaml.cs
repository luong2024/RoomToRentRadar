using RoomToRentRadar.PageModels;
using RoomToRentRadar.Services.Listings.Core;

namespace RoomToRentRadar.Pages.Controls.ListingEditor;

public partial class PhotosStepView : ContentView
{
    public PhotosStepView()
    {
        InitializeComponent();
    }

    // UC-30 step 1: a photo tile opens the options of the design (cover, order, 360°, delete).
    private async void OnPhotoTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is not ListingEditorPageModel model ||
            sender is not Element { BindingContext: ListingPhotoItem photo } ||
            Shell.Current is null)
        {
            return;
        }

        var actions = new List<(string Label, Action? Run)>();
        if (photo.CanBeCover && !photo.IsCover)
        {
            actions.Add((model.SetCoverText, () => model.SetCoverCommand.Execute(photo)));
        }

        actions.Add((model.MovePhotoLeftText, () => model.MovePhotoLeftCommand.Execute(photo)));
        actions.Add((model.MovePhotoRightText, () => model.MovePhotoRightCommand.Execute(photo)));
        actions.Add((photo.IsPanorama ? model.UnmarkPanoramaText : model.MarkPanoramaText,
            () => model.TogglePanoramaCommand.Execute(photo)));
        actions.Add((model.DeletePhotoText, () => model.DeletePhotoCommand.Execute(photo)));

        var choice = await Shell.Current.DisplayActionSheetAsync(
            model.PhotoSheetTitleText, model.CloseText, null, actions.Select(action => action.Label).ToArray());
        var picked = actions.FirstOrDefault(action => string.Equals(action.Label, choice, StringComparison.Ordinal));
        picked.Run?.Invoke();
    }
}
