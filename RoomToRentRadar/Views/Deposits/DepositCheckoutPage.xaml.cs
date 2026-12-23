using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar.Views.Deposits;

public partial class DepositCheckoutPage : ContentPage
{
    private readonly DepositCheckoutViewModel _viewModel;

    public DepositCheckoutPage(DepositCheckoutViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();

        try
        {
            await _viewModel.LoadCheckoutCommand.ExecuteAsync(null);
        }
        catch
        {
            // ViewModel handles and exposes user-safe load errors.
        }
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() =>
        _viewModel.ShouldBlockNavigation() || base.OnBackButtonPressed();
}
