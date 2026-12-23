using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar.Views.Deposits;

public partial class DepositNotificationsPage : ContentPage
{
    private readonly DepositNotificationsViewModel _viewModel;

    public DepositNotificationsPage(DepositNotificationsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        await _viewModel.RefreshAsync();
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }
}
