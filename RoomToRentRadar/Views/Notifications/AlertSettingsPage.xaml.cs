using RoomToRentRadar.ViewModels.Notifications;

namespace RoomToRentRadar.Views.Notifications;

public partial class AlertSettingsPage : ContentPage
{
    private readonly AlertSettingsViewModel _viewModel;

    public AlertSettingsPage(AlertSettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _viewModel.ConfirmDeleteHandler = ConfirmDeleteAsync;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }

    private Task<bool> ConfirmDeleteAsync(string searchName) =>
        DisplayAlertAsync(
            "Delete saved search alert?",
            $"You will no longer receive alerts for \"{searchName}\".",
            "Delete",
            "Cancel");
}
