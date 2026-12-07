using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class SavedSearchesPage : ContentPage
{
    private readonly SavedSearchesPageModel _viewModel;

    public SavedSearchesPage(SavedSearchesPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
        _viewModel.ActionSheetRequested = (title, cancel, destruction, buttons) =>
            Shell.Current is null
                ? Task.FromResult<string?>(null)
                : Shell.Current.DisplayActionSheetAsync(title, cancel, destruction, buttons);
        _viewModel.ConfirmDialogRequested = (title, message, accept, cancel) =>
            Shell.Current is null
                ? Task.FromResult(false)
                : Shell.Current.DisplayAlertAsync(title, message, accept, cancel);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.AppearAsync();
    }
}
