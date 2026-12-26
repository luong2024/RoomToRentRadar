using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages.Controls.Saved;

public partial class SavedSearchesContentView : ContentView
{
    public SavedSearchesContentView()
    {
        InitializeComponent();
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();

        if (BindingContext is not SavedSearchesPageModel viewModel)
        {
            return;
        }

        viewModel.ActionSheetRequested ??= (title, cancel, destruction, buttons) =>
            Shell.Current is null
                ? Task.FromResult<string?>(null)
                : Shell.Current.DisplayActionSheetAsync(title, cancel, destruction, buttons);
        viewModel.ConfirmDialogRequested ??= (title, message, accept, cancel) =>
            Shell.Current is null
                ? Task.FromResult(false)
                : Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
    }
}
