using RoomToRentRadar.ViewModels.RentalConfirmations;

namespace RoomToRentRadar.Views.RentalConfirmations;

public partial class RentalConfirmationFormPage : ContentPage
{
    private readonly RentalConfirmationFormViewModel viewModel;

    public RentalConfirmationFormPage(RentalConfirmationFormViewModel viewModel)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        viewModel.Activate();
        await viewModel.LoadFormCommand.ExecuteAsync(null);
    }

    protected override void OnDisappearing()
    {
        viewModel.Deactivate();
        base.OnDisappearing();
    }

    protected override bool OnBackButtonPressed() =>
        viewModel.ShouldBlockNavigation() || base.OnBackButtonPressed();
}
