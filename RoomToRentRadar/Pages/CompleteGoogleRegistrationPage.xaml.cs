using RoomToRentRadar.PageModels;

namespace RoomToRentRadar.Pages;

public partial class CompleteGoogleRegistrationPage : ContentPage
{
    private readonly CompleteGoogleRegistrationPageModel _viewModel;

    public CompleteGoogleRegistrationPage(CompleteGoogleRegistrationPageModel viewModel)
    {
        InitializeComponent();
        BindingContext = _viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _viewModel.InitializeFromPending();
    }
}
