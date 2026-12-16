using RoomToRentRadar.ViewModels.Deposits;

namespace RoomToRentRadar.Views.Deposits;

public partial class DepositPaymentResultPage : ContentPage
{
    private readonly DepositPaymentResultViewModel _viewModel;

    public DepositPaymentResultPage(DepositPaymentResultViewModel viewModel)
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
            await _viewModel.InitializeAndVerifyCommand.ExecuteAsync(null);
        }
        catch
        {
            // ViewModel captures and displays user-safe errors.
        }
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }
}
