using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadar.Views.RentalConfirmations;

public partial class RentalReviewDetailPage : ContentPage
{
    private readonly RentalReviewDetailViewModel _viewModel;

    public RentalReviewDetailPage(RentalReviewDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.Activate();
        await _viewModel.RefreshCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        _viewModel.Deactivate();
        base.OnDisappearing();
    }
}
